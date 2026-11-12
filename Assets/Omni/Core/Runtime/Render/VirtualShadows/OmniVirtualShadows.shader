// 仮想シャドウマップ(主光源)の画面空間のパス。OmniVirtualShadowsFeature が使う(Docs/Plans/VirtualShadowMaps.md)。
// 0 Request: 画素ごとに段とページを選び、要るページのビットを立てる(読み戻して CPU が割り当てる)。
// 1 Resolve: 画素ごとに段とページを引き、物理ページの深度と比べて、URP の画面空間の影(_ScreenSpaceShadowmapTexture)へ書く。
//            ページが無ければ粗い段を引き、どの段にも無ければ URP のカスケード影を使う。
// 2 ClearPage: ページの範囲(viewport)の深度を、光から最も遠い値で埋める。
// 位置: 画素の位置はカメラ(目)からの相対位置で戻す(Radial は OmniRadialScreenToPhysicalCameraRelative)。巨大な Unity の座標を float で引かない。
// 段の行列(_VsmLevelVP)もカメラからの相対位置を受け取る。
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

        #define VSM_MAX_LEVELS 16
        // 段ごと: 窓(光の座標の右・上)とカメラからの相対位置の正射影(Unity の規約。xy を窓の位置に使う)と、GPU の規約の行列(z を深度に使う)。
        float4x4 _VsmLevelVP[VSM_MAX_LEVELS];
        float4x4 _VsmLevelGpuVP[VSM_MAX_LEVELS];
        // x = 段の数, y = 段 0 の 1 テクセル(m), z = 1 段の 1 辺のページ数, w = 1 ページの 1 辺のテクセル数
        float4 _VsmParams;
        // x = 置き場の 1 辺のページ数, y = 1 / 置き場の 1 辺のテクセル数, z = 有効(0/1)
        float4 _VsmAtlasParams;
        // 光の座標の右・上(Unity の座標)。画素の大きさを光の座標で測るのに使う。
        float4 _VsmLightRight;
        float4 _VsmLightUp;
        // 診断(0 = 通常)。1 = ページが見つかったら 0.5、無ければ 1。2 = 置き場の深度。3 = 選んだ段 / 16。4 = 受け手の深度。
        float _VsmDebug;
        StructuredBuffer<uint> _VsmPageTable;
        // 画面の深度(VG の地形も書いた描画の深度。OmniVirtualShadowsFeature が渡す)。
        TEXTURE2D_X_FLOAT(_VsmSceneDepth);
        TEXTURE2D_FLOAT(_VsmAtlas);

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

        // 画素の地上の大きさ(光の座標で測った幅、m)から段を選ぶ(OmniVirtualShadowClipmap.SelectLevel と同じ式)。
        int VsmSelectLevel(float pixelMeters)
        {
            float ratio = pixelMeters / max(_VsmParams.y, 1e-12);
            int level = ratio <= 1.0 ? 0 : (int)floor(log2(ratio));
            return clamp(level, 0, (int)_VsmParams.x - 1);
        }

        // 画素が光の座標(右・上)で覆う大きさ(m)。画素の足跡は斜めから見ると細長くなるので、短い方の幅(最小特異値)で段を選ぶ
        // (長い方で選ぶと、短い方向で 1 テクセルが何画素にもなり、影の縁が階段になった)。細長さは 2 倍までで打ち切る
        // (テクセルを 1/k にするとページは k² 倍になる。2 倍なら 4 倍まで。地面を見下ろす角度が 30 度以上なら 1 画素 1 テクセル、それより浅いと奥行き方向に粗くなる)。
        float VsmPixelMeters(float3 relative)
        {
            float3 dx = ddx(relative), dy = ddy(relative);
            float2 lx = float2(dot(dx, _VsmLightRight.xyz), dot(dx, _VsmLightUp.xyz));
            float2 ly = float2(dot(dy, _VsmLightRight.xyz), dot(dy, _VsmLightUp.xyz));
            float a = dot(lx, lx), b = dot(lx, ly), c = dot(ly, ly);
            float discriminant = sqrt(max(0.0, (a - c) * (a - c) + 4.0 * b * b));
            float major = sqrt(max(1e-20, 0.5 * (a + c + discriminant)));
            float minor = sqrt(max(1e-20, (a * c - b * b) / max(1e-20, 0.5 * (a + c + discriminant))));
            return max(minor, major / 2.0);
        }

        // 段 level の窓の中の位置(ページの単位)。窓の外なら false。
        bool VsmWindowPosition(int level, float3 relative, out float2 window)
        {
            float4 clip = mul(_VsmLevelVP[level], float4(relative, 1.0));
            window = (clip.xy * 0.5 + 0.5) * _VsmParams.z;
            return all(window >= 0.0) && all(window < _VsmParams.z) && abs(clip.z) <= 1.0;
        }

        // 画素の影(1 = 光が当たる、0 = 影)。どの段にもページが無ければ -1。
        float VsmSample(int firstLevel, float3 relative)
        {
            int levels = (int)_VsmParams.x;
            int pagesPerAxis = (int)_VsmParams.z;
            [loop]
            for (int level = firstLevel; level < levels; level++)
            {
                float2 window;
                if (!VsmWindowPosition(level, relative, window))
                    continue;
                int2 page = (int2)floor(window);
                uint entry = _VsmPageTable[level * pagesPerAxis * pagesPerAxis + page.y * pagesPerAxis + page.x];
                if (entry == 0u)
                    continue;
                uint slot = entry - 1u;
                uint physicalPerAxis = (uint)_VsmAtlasParams.x;
                float2 local = window - page;
                float2 slotOrigin = float2(slot % physicalPerAxis, slot / physicalPerAxis) * _VsmParams.w;
                // ページの縁のテクセルを跨がない(隣のページは別の場所)。テクセルの中心を引く。
                float2 atlasTexel = clamp(floor(slotOrigin + local * _VsmParams.w) + 0.5, slotOrigin + 0.5, slotOrigin + _VsmParams.w - 0.5);
                // 置き場は viewport(左下が原点)へ GL.GetGPUProjectionMatrix(…, true) で描いたので、同じ向きの UV で引く(D3D の行の向きは Unity が合わせる)。
                float caster = SAMPLE_TEXTURE2D_LOD(_VsmAtlas, sampler_PointClamp, atlasTexel * _VsmAtlasParams.y, 0).r;
                float receiver = mul(_VsmLevelGpuVP[level], float4(relative, 1.0)).z;
                if (_VsmDebug > 1.5 && _VsmDebug < 2.5) return saturate(caster * 4.0);
                if (_VsmDebug > 3.5) return saturate(receiver * 4.0);
            #if UNITY_REVERSED_Z
                return caster > receiver ? 0.0 : 1.0;
            #else
                return caster < receiver ? 0.0 : 1.0;
            #endif
            }
            return -1.0;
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
                float deviceDepth = LOAD_TEXTURE2D_X(_VsmSceneDepth, (uint2)input.positionCS.xy).r;
            #if !UNITY_REVERSED_Z
                deviceDepth = deviceDepth * 2.0 - 1.0;
            #endif
                float3 relative = VsmCameraRelative(input.texcoord.xy, deviceDepth);
                float pixelMeters = VsmPixelMeters(relative);
            #if UNITY_REVERSED_Z
                bool background = deviceDepth <= 0.0;
            #else
                bool background = deviceDepth >= 1.0;
            #endif
                if (!background)
                {
                    int levels = (int)_VsmParams.x;
                    int pagesPerAxis = (int)_VsmParams.z;
                    // 選んだ段のページと、その 3 段粗いページ(ページの数は 1/64)に印を付ける。粗い方は、細かいページがまだ無い間・置き場が足りない間の代わり。
                    int selected = VsmSelectLevel(pixelMeters);
                    int marked = 0;
                    for (int level = selected; level < levels && marked < 2; level++)
                    {
                        if (marked == 1 && level < selected + 3 && level < levels - 1)
                            continue;
                        float2 window;
                        if (!VsmWindowPosition(level, relative, window))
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
                float deviceDepth = LOAD_TEXTURE2D_X(_VsmSceneDepth, (uint2)input.positionCS.xy).r;
            #if !UNITY_REVERSED_Z
                deviceDepth = deviceDepth * 2.0 - 1.0;
            #endif
                float3 relative = VsmCameraRelative(input.texcoord.xy, deviceDepth);
                float pixelMeters = VsmPixelMeters(relative);
                if (_VsmDebug > 2.5 && _VsmDebug < 3.5) return VsmSelectLevel(pixelMeters) / 16.0;
                float shadow = _VsmAtlasParams.z > 0.5 ? VsmSample(VsmSelectLevel(pixelMeters), relative) : -1.0;
                if (_VsmDebug > 0.5 && _VsmDebug < 1.5) return shadow < 0.0 ? 1.0 : 0.5;
                if (_VsmDebug > 1.5) return shadow < 0.0 ? 1.0 : shadow;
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
            Name "ClearPage"
            ZTest Always
            ZWrite On
            Cull Off
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment ClearPage

            half4 ClearPage(Varyings input, out float depth : SV_Depth) : SV_Target
            {
            #if UNITY_REVERSED_Z
                depth = 0.0;
            #else
                depth = 1.0;
            #endif
                return 0;
            }
            ENDHLSL
        }
    }
}
