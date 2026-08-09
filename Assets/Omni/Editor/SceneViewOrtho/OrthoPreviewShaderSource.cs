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
        /// <summary>生成されるShaderの名前（<c>Shader.Find</c>では検索しない。動的生成のみ）。</summary>
        internal const string ShaderName = "Hidden/Omni/OrthoScenePreview";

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
                float _OrthoWarp_Hw;
                float _OrthoWarp_Hh;
                float _OrthoWarp_Dz;
                float _OrthoWarp_SmaxX;
                float _OrthoWarp_SmaxY;
                float _OrthoWarp_SmaxZ;
                float4 _MainTex_ST;
                half4 _Color;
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

            Varyings OrthoPreviewVertex(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 warpedWS = OrthoWarpPosition(positionWS);
                output.positionCS = TransformWorldToHClip(warpedWS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half4 OrthoPreviewFragment(Varyings input) : SV_TARGET
            {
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
