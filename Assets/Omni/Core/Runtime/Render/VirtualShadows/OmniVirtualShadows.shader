// 仮想シャドウマップ(主光源)の画面空間のパス。OmniVirtualShadowsFeature が使う(Docs/Plans/VirtualShadowMaps.md)。
// 0 Request: 画素ごとに段とページを選び、要るページのビットを立てる(読み戻して CPU が割り当てる)。
// 1 Resolve: 画素ごとに段とページを引き、物理ページの深度と比べて、URP の画面空間の影(_ScreenSpaceShadowmapTexture)へ書く。
//            ページが無ければ粗い段を引き、どの段にも無ければ URP のカスケード影を使う。
// 2 ClearPage: ページの範囲(viewport)の深度を、光から最も遠い値で埋める。
// 位置: 画素の位置はカメラ(目)からの相対位置で戻す(Radial は OmniRadialScreenToPhysicalCameraRelative)。巨大な Unity の座標を float で引かない。
// 段の行列(_OmniVsmLevelVP)もカメラからの相対位置を受け取る。値と関数は OmniVirtualShadowSampling.hlsl。
Shader "Hidden/Omni/VirtualShadows"
{
    SubShader
    {
        Tags{ "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True"}

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/EntityLighting.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/ImageBasedLighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpaceShadows.hlsl"

        // 段・ページ表・置き場の値と、影を引く関数(地形などのシェーダーと共通)。
        #include "Assets/Omni/Core/Runtime/Render/VirtualShadows/OmniVirtualShadowSampling.hlsl"

        // 診断(0 = 通常)。1 = ページが見つかったら 0.5、無ければ 1。3 = 選んだ段 / 16。5 = 全画素 0.3。6 = 深度が背景なら 1、物があれば 0.3。
        float _VsmDebug;
        // 画面の深度(OmniVirtualShadowsFeature が渡す)。描画の深度と、カメラの深度 texture の 2 つを読み、手前の方を使う
        // (VG の地形は、Depth Priming なら描画の深度へ、そうでなければカメラの深度 texture へ先に書く。片方だけ読むと地形が抜けた)。
        TEXTURE2D_X_FLOAT(_VsmSceneDepth);
        TEXTURE2D_X_FLOAT(_VsmSceneDepth2);

        float VsmLoadDepth(float2 pixel)
        {
            float a = LOAD_TEXTURE2D_X(_VsmSceneDepth, (uint2)pixel).r;
            float b = LOAD_TEXTURE2D_X(_VsmSceneDepth2, (uint2)pixel).r;
        #if UNITY_REVERSED_Z
            return max(a, b);
        #else
            return min(a, b);
        #endif
        }

        // 画素のカメラ(目)からの相対位置(m)。
        float3 VsmCameraRelative(float2 uv, float deviceDepth)
        {
            if (!OmniRadialScreenEnabled())
            {
                float4 positionCS = ComputeClipSpacePosition(uv, deviceDepth);
                float4 positionVS = mul(UNITY_MATRIX_I_P, positionCS);
                positionVS.xyz /= positionVS.w;
                return mul((float3x3)UNITY_MATRIX_I_V, positionVS.xyz);
            }
            float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
                ComputeClipSpacePosition(uv, deviceDepth),
                OmniRadialRawDepthFromNdc(deviceDepth), OmniRadialMappedProjectionDepthRow(), OmniRadialSplitProjectionEnabled());
            float3 mappedCameraRelative =
                _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
                _OmniRadialCamera_ViewRow1.xyz * mappedView.y +
                _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
            return OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative);
        }
        ENDHLSL

        Pass
        {
            Name "Request"
            ZTest Always
            ZWrite Off
            Cull Off
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Request
            RWStructuredBuffer<uint> _VsmRequests : register(u1);

            half4 Request(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float deviceDepth = VsmLoadDepth(input.positionCS.xy);
            #if !UNITY_REVERSED_Z
                deviceDepth = deviceDepth * 2.0 - 1.0;
            #endif
                float3 relative = VsmCameraRelative(input.texcoord.xy, deviceDepth);
                float pixelMeters = OmniVsmPixelMeters(relative);
            #if UNITY_REVERSED_Z
                bool background = deviceDepth <= 0.0;
            #else
                bool background = deviceDepth >= 1.0;
            #endif
                if (!background)
                {
                    int levels = (int)_OmniVsmParams.x;
                    int pagesPerAxis = (int)_OmniVsmParams.z;
                    // 選んだ段のページと、その 3 段粗いページ(ページの数は 1/64)に印を付ける。粗い方は、細かいページがまだ無い間・置き場が足りない間の代わり。
                    int selected = OmniVsmSelectLevel(pixelMeters);
                    int marked = 0;
                    for (int level = selected; level < levels && marked < 2; level++)
                    {
                        if (marked == 1 && level < selected + 3 && level < levels - 1)
                            continue;
                        float2 window;
                        if (!OmniVsmWindowPosition(level, relative, window))
                            continue;
                        int2 page = (int2)floor(window);
                        uint bit = (uint)(level * pagesPerAxis * pagesPerAxis + page.y * pagesPerAxis + page.x);
                        InterlockedOr(_VsmRequests[bit >> 5], 1u << (bit & 31u));
                        marked++;
                    }
                }
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "Resolve"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Resolve
            #define _MAIN_LIGHT_SHADOWS_CASCADE

            half4 Resolve(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float deviceDepth = VsmLoadDepth(input.positionCS.xy);
            #if !UNITY_REVERSED_Z
                deviceDepth = deviceDepth * 2.0 - 1.0;
            #endif
                // 診断 5 = 全画素 0.3(受け手がこの画像を読んでいるか)。6 = 深度が背景なら 1、物があれば 0.3(この時点の深度に物が入っているか)。
                if (_VsmDebug > 4.5 && _VsmDebug < 5.5) return 0.3;
            #if UNITY_REVERSED_Z
                if (_VsmDebug > 5.5 && _VsmDebug < 6.5) return deviceDepth <= 0.0 ? 1.0 : 0.3;
            #else
                if (_VsmDebug > 5.5 && _VsmDebug < 6.5) return deviceDepth >= 1.0 ? 1.0 : 0.3;
            #endif
                float3 relative = VsmCameraRelative(input.texcoord.xy, deviceDepth);
                float pixelMeters = OmniVsmPixelMeters(relative);
                if (_VsmDebug > 2.5 && _VsmDebug < 3.5) return OmniVsmSelectLevel(pixelMeters) / 16.0;
                float shadow = _OmniVsmAtlasParams.z > 0.5 ? OmniVsmSample(OmniVsmSelectLevel(pixelMeters), relative) : -1.0;
                if (_VsmDebug > 0.5 && _VsmDebug < 1.5) return shadow < 0.0 ? 1.0 : 0.5;
                if (shadow < 0.0)
                {
                    // どの段にもページが無い: URP のカスケード影(Fail Closed: 光が当たっていると決めつけない)。
                    float3 world = relative + _WorldSpaceCameraPos;
                    shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(world));
                }
                else
                {
                    shadow = lerp(1.0, shadow, GetMainLightShadowParams().x);
                }
                return shadow;
            }
            ENDHLSL
        }

        Pass
        {
            // タイル(作業用の深度)から、1 ページ分を置き場のスロットへ写す。viewport = スロット。
            Name "CopyPage"
            ZTest Always
            ZWrite On
            Cull Off
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CopyPage
            TEXTURE2D_FLOAT(_VsmTile);
            // xy = 作業用の深度の中のページの左下(テクセル), z = 1 ページのテクセル数, w = 1 / 作業用の深度の 1 辺のテクセル数
            float4 _VsmCopySource;

            half4 CopyPage(Varyings input, out float depth : SV_Depth) : SV_Target
            {
                float2 uv = (_VsmCopySource.xy + input.texcoord.xy * _VsmCopySource.z) * _VsmCopySource.w;
                depth = SAMPLE_TEXTURE2D_LOD(_VsmTile, sampler_PointClamp, uv, 0).r;
                return 0;
            }
            ENDHLSL
        }
    }
}
