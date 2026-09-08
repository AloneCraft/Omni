namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Orthographic対数投影の、ワープ後シーンプレビュー用シェーダーのソースです。
    /// <c>Assets/</c>へ<c>.shader</c>ファイルとして保存せず、Editor実行中に
    /// <c>UnityEditor.ShaderUtil.CreateShaderAsset</c>でメモリ上へ動的コンパイルするための
    /// ShaderLab全文をここに文字列として保持します（ScaleView_Plan E-3節）。
    /// <para>
    /// 頂点シェーダーは<c>OrthoProjectionMath</c>の有界カーブ（<c>Bounded(q)</c>、
    /// ScaleView_Plan A-1/A-2節）をHLSLへ移植し、カメラのRight/Up/Forwardが正規直交基底である
    /// ことを利用して内積3回でカメラローカル空間へ変換します（クォータニオン演算は不要）。
    /// </para>
    /// <para>
    /// ShaderLabの<c>"RenderPipeline"</c>タグは付けません。<c>Graphics.DrawMeshNow</c> +
    /// <c>Material.SetPass(0)</c>はレガシーimmediate-mode経路のためで、既存
    /// <c>Assets/Omni/Editor/Sharders/RadialWireDebug.shader</c>と同じ方針です。
    /// </para>
    /// </summary>
    internal static class OrthoPreviewShaderSource
    {
        internal const string Source = @"
Shader ""Hidden/Omni/OrthoScenePreview""
{
    Properties
    {
        _MainTex(""Texture"", 2D) = ""white"" {}
        _Color(""Color"", Color) = (1, 1, 1, 1)
        _OrthoWarp_CamPos(""Warp Camera Position"", Vector) = (0, 0, 0, 0)
        _OrthoWarp_CamRight(""Warp Camera Right"", Vector) = (1, 0, 0, 0)
        _OrthoWarp_CamUp(""Warp Camera Up"", Vector) = (0, 1, 0, 0)
        _OrthoWarp_CamForward(""Warp Camera Forward"", Vector) = (0, 0, 1, 0)
        _OrthoWarp_Hw(""Warp Half Width"", Float) = 8
        _OrthoWarp_Hh(""Warp Half Height"", Float) = 4.5
        _OrthoWarp_Dz(""Warp Half Depth"", Float) = 4.5
        _OrthoWarp_SmaxX(""Warp Smax X"", Float) = 2
        _OrthoWarp_SmaxY(""Warp Smax Y"", Float) = 2
        _OrthoWarp_SmaxZ(""Warp Smax Z"", Float) = 2
        _OrthoWarp_ObjectRelative(""Object Relative"", Vector) = (0, 0, 0, 0)
        _OrthoWarp_ObjectExponents(""Object Exponents"", Vector) = (0, 0, 0, 0)
        _OrthoWarp_ObjectBasisRow0(""Object Basis Row 0"", Vector) = (1, 0, 0, 0)
        _OrthoWarp_ObjectBasisRow1(""Object Basis Row 1"", Vector) = (0, 1, 0, 0)
        _OrthoWarp_ObjectBasisRow2(""Object Basis Row 2"", Vector) = (0, 0, 1, 0)
        _OrthoWarp_LogicalNear(""Logical Near Clip"", Float) = 0
        _OrthoWarp_DepthOffset(""Warp Origin Depth Offset"", Float) = 0
    }

    SubShader
    {
        Tags
        {
            ""RenderType"" = ""Opaque""
            ""Queue"" = ""Geometry""
        }

        Cull Back
        ZWrite On
        ZTest LEqual

        Pass
        {
            HLSLPROGRAM
            #pragma vertex OrthoPreviewVertex
            #pragma fragment OrthoPreviewFragment

            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""

            CBUFFER_START(UnityPerMaterial)
                float4 _OrthoWarp_CamPos;
                float4 _OrthoWarp_CamRight;
                float4 _OrthoWarp_CamUp;
                float4 _OrthoWarp_CamForward;
                float4 _OrthoWarp_ObjectRelative;
                float4 _OrthoWarp_ObjectExponents;
                float4 _OrthoWarp_ObjectBasisRow0;
                float4 _OrthoWarp_ObjectBasisRow1;
                float4 _OrthoWarp_ObjectBasisRow2;
                float _OrthoWarp_Hw;
                float _OrthoWarp_Hh;
                float _OrthoWarp_Dz;
                float _OrthoWarp_SmaxX;
                float _OrthoWarp_SmaxY;
                float _OrthoWarp_SmaxZ;
                float _OrthoWarp_LogicalNear;
                float _OrthoWarp_DepthOffset;
                float4 _MainTex_ST;
                float4 _Color;
            CBUFFER_END

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                // 圧縮前の論理 view depth から論理 Near を引いた符号付き距離。
                // 負の側がクリップ対象。ワープ後の座標や深度から逆算はしない。
                float logicalNearDistance : TEXCOORD1;
            };

            // ScaleView_Plan A-1/A-2節のBounded(q)。q<=1で恒等、q>1でsmaxへ漸近する
            // 対数圧縮。境界q=1で位置・傾き（=1）とも連続。
            float OrthoBounded(float q, float smax)
            {
                if (q <= 1.0) return q;
                float k = 0.69314718 / (smax - 1.0); // ln2/(smax-1)
                return smax - ((smax - 1.0) / (1.0 + (k * log2(q))));
            }

            // ScaleView_Plan N節: X/Yはそれぞれ独立にOrthoBoundedへ通す（かつてのr=max(|qx|,|qy|)
            // による単一スカラー圧縮は、四隅ドラッグ（K節）でHw/Hhの画面比率が非対称になりうる
            // ため廃止した。水平線・垂直線は圧縮後も直線のまま保たれる。
            float3 OrthoWarpPosition(float3 positionWS)
            {
                float3 rel = positionWS - _OrthoWarp_CamPos.xyz;
                float x = dot(rel, _OrthoWarp_CamRight.xyz);
                float y = dot(rel, _OrthoWarp_CamUp.xyz);
                float z = dot(rel, _OrthoWarp_CamForward.xyz);

                float qx = x / _OrthoWarp_Hw;
                float qy = y / _OrthoWarp_Hh;
                float warpedX = sign(qx) * OrthoBounded(abs(qx), _OrthoWarp_SmaxX);
                float warpedY = sign(qy) * OrthoBounded(abs(qy), _OrthoWarp_SmaxY);

                float qz = z / _OrthoWarp_Dz;
                float warpedZ = sign(qz) * OrthoBounded(abs(qz), _OrthoWarp_SmaxZ) * _OrthoWarp_Dz;

                return _OrthoWarp_CamPos.xyz
                    + (_OrthoWarp_CamRight.xyz   * (warpedX * _OrthoWarp_Hw))
                    + (_OrthoWarp_CamUp.xyz      * (warpedY * _OrthoWarp_Hh))
                    + (_OrthoWarp_CamForward.xyz * warpedZ);
            }

            // LogicalRenderPose??????2?????????????float??????
            void OrthoAddExponentVectors(float3 leftMantissa,float leftExponent,float3 rightMantissa,float rightExponent,out float3 resultMantissa,out float resultExponent)
            {
                resultExponent=max(leftExponent,rightExponent);
                float leftShift=clamp(leftExponent-resultExponent,-126.0,0.0);
                float rightShift=clamp(rightExponent-resultExponent,-126.0,0.0);
                resultMantissa=(leftMantissa*exp2(leftShift))+(rightMantissa*exp2(rightShift));
            }

            float OrthoMapAxisExponent(float mantissa,float exponent,float halfExtent,float smax)
            {
                float magnitude=abs(mantissa);
                if(magnitude<=0.0)
                {
                    return 0.0;
                }

                // 長さの固定床(旧0.1mm)はナノ対象を消すため、float正規化数の床だけを使います。
                float safeHalfExtent=max(halfExtent,1.175494351e-38);
                float safeSmax=max(smax,1.0001);
                float log2Q=log2(magnitude)+exponent-log2(safeHalfExtent);
                float signValue=sign(mantissa);
                if(log2Q<=0.0)
                {
                    return signValue*exp2(clamp(log2Q,-126.0,0.0));
                }

                float smaxMinusOne=safeSmax-1.0;
                float k=0.69314718/smaxMinusOne;
                return signValue*(safeSmax-(smaxMinusOne/(1.0+(k*log2Q))));
            }

            float3 OrthoWarpRelativeExponent(float3 relativeMantissa,float relativeExponent)
            {
                float3 cameraMantissa=float3(
                    dot(relativeMantissa,_OrthoWarp_CamRight.xyz),
                    dot(relativeMantissa,_OrthoWarp_CamUp.xyz),
                    dot(relativeMantissa,_OrthoWarp_CamForward.xyz));
                float warpedX=OrthoMapAxisExponent(
                    cameraMantissa.x,relativeExponent,_OrthoWarp_Hw,_OrthoWarp_SmaxX);
                float warpedY=OrthoMapAxisExponent(
                    cameraMantissa.y,relativeExponent,_OrthoWarp_Hh,_OrthoWarp_SmaxY);
                float warpedZ=OrthoMapAxisExponent(
                    cameraMantissa.z,relativeExponent,_OrthoWarp_Dz,_OrthoWarp_SmaxZ);
                // 絶対world座標へ戻すと巨大な共通原点に極小差分が吸収されます。
                // 圧縮結果を直接view空間へ渡します（Unityのview前方は-Z）。
                return float3(warpedX*_OrthoWarp_Hw, warpedY*_OrthoWarp_Hh,
                    -(warpedZ*_OrthoWarp_Dz+_OrthoWarp_DepthOffset));
            }

            // 論理 Near 平面までの符号付き距離です。負ならカメラ前方の Near より手前で、
            // クリップ対象になります。
            //
            // 使うのは「圧縮前の」カメラ相対論理ベクトル（仮数＋2進指数）で、
            // 前方成分を取るだけです。ワープ後の座標や深度バッファ値からの逆算はしません
            // （逆写像は指数関数なので fp32 の丸めが増幅されます）。平行投影なので画角が無く、
            // 画面中央でも四隅でも同一の平面になります。
            //
            // 指数は float の正規化数の範囲へクランプします。上に振り切れた場合、
            // 前方なら「十分遠い」= 可視、後方なら「十分手前」= クリップという正しい側へ
            // 飽和します。下に振り切れた場合は 0 に潰れ、-Near となってクリップされます
            // （＝カメラ位置そのもの）。
            float OrthoLogicalNearDistance(float3 relativeMantissa,float relativeExponent)
            {
                float forwardMantissa=dot(relativeMantissa,_OrthoWarp_CamForward.xyz);
                float scale=exp2(clamp(relativeExponent,-125.0,125.0));
                return (forwardMantissa*scale)+_OrthoWarp_DepthOffset-_OrthoWarp_LogicalNear;
            }

            Varyings OrthoPreviewVertex(Attributes input)
            {
                Varyings output;
                float3x3 basis=float3x3(
                    _OrthoWarp_ObjectBasisRow0.xyz,
                    _OrthoWarp_ObjectBasisRow1.xyz,
                    _OrthoWarp_ObjectBasisRow2.xyz);
                float3 localMantissa=mul(basis,input.positionOS.xyz);
                float3 relativeMantissa;
                float relativeExponent;
                OrthoAddExponentVectors(
                    _OrthoWarp_ObjectRelative.xyz,
                    _OrthoWarp_ObjectExponents.x,
                    localMantissa,
                    _OrthoWarp_ObjectExponents.y,
                    relativeMantissa,
                    relativeExponent);
                float3 warpedVS=OrthoWarpRelativeExponent(relativeMantissa,relativeExponent);
                output.positionCS=mul(UNITY_MATRIX_P,float4(warpedVS,1.0));
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.logicalNearDistance=OrthoLogicalNearDistance(
                    relativeMantissa,relativeExponent);
                return output;
            }

            float4 OrthoPreviewFragment(Varyings input) : SV_TARGET
            {
                // 論理 Near 平面での部分クリップ。Renderer 単位で消すのではなくピクセル単位で
                // 落とすため、平面を横切るメッシュは切断されたように部分描画されます。
                clip(input.logicalNearDistance);
                half4 texColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                return texColor * _Color;
            }
            ENDHLSL
        }
    }
}
";
    }
}
