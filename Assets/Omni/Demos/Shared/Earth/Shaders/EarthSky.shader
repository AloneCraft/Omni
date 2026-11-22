// 地球の大気の合成(空・空気遠近・地球の縁の光)。不透明描画の後に全画面で 1 回描きます(EarthSkyRenderer)。
// 深度バッファは写像(Radial)後の空間なので、OmniRadialScreenToPhysicalCameraRelative で物理距離へ戻してから散乱を積分します。
// 視線方向は写像の前後で同じです。遠方で地球へ当たる画素は、深度の量子化を避けるため球との解析交点距離を使います。
// 大気モデルと定数は Common/EarthAtmosphere.hlsl。計算は天体座標(km)で行い、視線はワールドの向きから天体座標へ回します。
// カメラが大気の中にあるとき、空の画素は SkyView LUT から描きます。大気の外(宇宙)では、地球の縁の細い光を解像するため
// 空の画素もレイマーチします。形状のある画素の空気遠近は、カメラが大気の中にあり 200 km 以内なら froxel(Pass 1 が毎フレーム作る
// 32^3 の格子)から引き、それ以外は画素ごとに 32 段のレイマーチです。
// ブラウザ版(WebGPU)でも同じ経路で動くよう、DXC(#pragma use_dxc)と compute は使いません。
Shader "Hidden/Omni/Earth/Sky"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAtmosphere.hlsl"
        #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthClouds.hlsl"
        #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthRegion.hlsl"
        #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthHaze.hlsl"

        // 空気遠近の froxel。カメラの視錐台を画面 32x32、奥行き 32 段に分け、各点までの散乱光と透過率を 1 フレームに 1 回だけ積分します。
        // 32 段は 256x128 のアトラスに 8x4 枚で並べます。奥行きの段 k の距離は 200 km * ((k+1)/32)^2 で、近いほど細かくなります。
        #define EARTH_FROXEL_SIZE 32
        #define EARTH_FROXEL_MAX_KM 200.0
        float EarthFroxelDistance(int slice)
        {
            float x = (slice + 1.0) / EARTH_FROXEL_SIZE;
            return EARTH_FROXEL_MAX_KM * x * x;
        }

        // 画面 uv の視線の向き(天体座標)。
        float3 EarthViewDirection(float2 uv)
        {
            float3 nearWS = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
            return EarthWorldToBody(normalize(nearWS - _WorldSpaceCameraPos));
        }

        // x: 大気の重み(0〜1)、y: 高度で決まる露出の基準(倍)、z: 自動露出の目標(画面の対数平均の明るさを、この値(log2)に写す)。EarthSkyRenderer がカメラごとに渡します。
        float4 _EarthSkyBlend;
        // 自動露出。x: 露出の下限(log2)、y: 上限(log2)、z: 今回の測定値へ寄せる割合(0〜1)、w: 前のフレームの露出があるか(1 / 0)。
        // 下限と上限は高度で決まり、宇宙(100 km 以上)では両方 0(露出 1 倍の固定。写真と比べる絵を変えない)。
        float4 _EarthExposureParams;
        // 前のフレームの露出(log2、1x1)。カメラごと(Pass 4 が書きます)。
        TEXTURE2D(_EarthExposurePrevious);

        // このフレームで使う露出(log2)。前のフレームの値を、今の高度の下限と上限に収めます(宇宙へ出た瞬間に 1 倍へ戻る)。
        // 前のフレームの値が無いカメラ(描き始め)は、高度で決まる基準を使います。合成(Pass 0)と測定(Pass 4)が同じ値を使います。
        float EarthExposureLog2()
        {
            float value = _EarthExposureParams.w > 0.5
                ? LOAD_TEXTURE2D(_EarthExposurePrevious, int2(0, 0)).r
                : log2(max(_EarthSkyBlend.y, 1.0));
            return clamp(value, _EarthExposureParams.x, _EarthExposureParams.y);
        }
        ENDHLSL

        HLSLINCLUDE
        #include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"
        // カメラの深度アタッチメント(Radial の写像後の深度)。EarthSkyRenderer がパスごとに渡します。
        TEXTURE2D_X_FLOAT(_EarthSkyDepth);

        // 画面の画素(uv と深度バッファの値)の、カメラから見た物理の位置(m、ワールドの軸)。
            // Radial では、深度は写像後の空間で、しかも写像用の別の投影(分割投影)で書かれることがあります。
            // 本体の画面空間の影(RadialScreenSpaceShadows.hlsl、RadialVfxInject.hlsl)と同じ手順で、写像後の視点座標を戻してから物理へ戻します。
            // カメラの逆行列だけで戻すと、分割投影のときに距離が短く出ます(高度 20 km で、霞みが足元だけ薄くなった)。
            float3 EarthPhysicalCameraRelative(float2 uv, float rawDepth)
            {
                if (!OmniRadialScreenEnabled())
                {
                    return ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP) - _WorldSpaceCameraPos;
                }
                bool split = OmniRadialSplitProjectionEnabled();
                float3 mappedView = OmniRadialResolveMappedView(UNITY_MATRIX_I_P,
                    ComputeClipSpacePosition(uv, split ? OmniRadialNdcFromRawDepth(rawDepth) : rawDepth),
                    rawDepth, OmniRadialMappedProjectionDepthRow(), split);
                float3 mappedCameraRelative =
                    _OmniRadialCamera_ViewRow0.xyz * mappedView.x +
                    _OmniRadialCamera_ViewRow1.xyz * mappedView.y +
                    _OmniRadialCamera_ViewRow2.xyz * mappedView.z;
                return OmniRadialScreenToPhysicalCameraRelative(mappedCameraRelative);
            }

        // 再投影の行列(カメラの位置を除いた、向きと投影だけの行列)。今のフレームと前のフレーム。EarthSkyRenderer がカメラごとに渡します。
        // 雲は地球に固定されているので、雲の点を前の目の位置から見た向きにし、前の行列で画面へ写すと、前のフレームでの位置になります。
        float4x4 _EarthCloudViewProjection;
        float4x4 _EarthCloudPreviousViewProjection;
        // xyz: 前のフレームの目の位置(km、天体座標)。w: 揺らぎを変えるフレームの番号。
        float4 _EarthCloudPreviousEye;

        // 天体座標の向きをワールドの向きへ戻します(EarthWorldToBody の逆。回転なので転置)。
        float3 EarthBodyToWorld(float3 v)
        {
            return _EarthBodyRow0.xyz * v.x + _EarthBodyRow1.xyz * v.y + _EarthBodyRow2.xyz * v.z;
        }

        // 深度の値が空(何も描かれていない)か。
        bool EarthIsSkyDepth(float rawDepth)
        {
            #if UNITY_REVERSED_Z
            return rawDepth <= 1e-7;
            #else
            return rawDepth >= 1 - 1e-7;
            #endif
        }
        ENDHLSL

        Pass
        {
            Name "EarthSkyComposite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5

            // 診断表示(0 = 通常、1 = 視線方向、2 = 物理距離の対数、3 = 空の画素判定、9 = froxel を使わず画素ごとのレイマーチ)。global の値です。
            float _EarthSkyDebug;
            TEXTURE2D(_EarthFroxelInscatter);
            TEXTURE2D(_EarthFroxelTransmittance);
            // 立体の雲(Pass 3 が履歴と混ぜた結果)。色は不透明度を掛けた後の放射輝度と不透明度、動きの z は雲までの距離(km)。
            TEXTURE2D(_EarthCloudVolume);
            TEXTURE2D(_EarthCloudVolumeMotion);
            static const int ViewSteps = 32;

            // 背景(星空)を、手前の空の明るさに応じて弱めます。昼の空では星は見えません(空の明るさに比べて、星は桁違いに暗い)。
            // 星空の材質は暗い空に合わせた明るさで描かれているので、空の放射輝度から見えやすさを決めます(宇宙の暗い空では 1 のまま)。
            float EarthBackgroundVisibility(float3 skyRadiance)
            {
                return exp(-dot(skyRadiance, float3(0.2126, 0.7152, 0.0722)) * 60.0);
            }

            void EarthFroxelFetch(int slice, float2 local, out float3 light, out float3 transmittance)
            {
                float2 tile = float2(slice % 8, slice / 8);
                float2 atlasUv = (tile * EARTH_FROXEL_SIZE + local) / float2(8 * EARTH_FROXEL_SIZE, 4 * EARTH_FROXEL_SIZE);
                light = SAMPLE_TEXTURE2D_LOD(_EarthFroxelInscatter, sampler_LinearClamp, atlasUv, 0).rgb;
                transmittance = SAMPLE_TEXTURE2D_LOD(_EarthFroxelTransmittance, sampler_LinearClamp, atlasUv, 0).rgb;
            }

            // 画面 uv の画素の、カメラから距離 distanceKm までの散乱光と透過率を froxel から引きます(奥行きは隣の 2 段を線形補間、距離 0 は散乱 0・透過 1)。
            void EarthSampleFroxel(float2 uv, float distanceKm, out float3 light, out float3 transmittance)
            {
                float s = sqrt(saturate(distanceKm / EARTH_FROXEL_MAX_KM)) * EARTH_FROXEL_SIZE - 1.0;
                // タイルの境界をまたいで隣のタイルを混ぜないよう、画素中心の範囲に収めます。
                float2 local = clamp(uv * EARTH_FROXEL_SIZE, 0.5, EARTH_FROXEL_SIZE - 0.5);
                int s0 = (int)floor(s);
                float f = s - s0;
                float3 l0 = 0;
                float3 t0 = 1;
                if (s0 >= 0)
                {
                    EarthFroxelFetch(min(s0, EARTH_FROXEL_SIZE - 1), local, l0, t0);
                }
                float3 l1, t1;
                EarthFroxelFetch(min(s0 + 1, EARTH_FROXEL_SIZE - 1), local, l1, t1);
                light = lerp(l0, l1, f);
                transmittance = lerp(t0, t1, f);
            }

            // 雲の 1 層を重ねます。背景の色 color は、カメラから雲までの散乱光 L と透過率 T を使って
            // color × (1 − α) + α × (L + T × 雲の色) にします(雲より奥の散乱は、元の色に含まれています)。
            void EarthApplyCloudLayer(inout float3 color, float3 origin, float3 direction, float start, float t, float4 cloud, float2 uv, bool froxel)
            {
                if (cloud.a <= 0.001)
                {
                    return;
                }
                float3 light = 0;
                float3 transmittance = 1;
                if (froxel && t <= EARTH_FROXEL_MAX_KM)
                {
                    EarthSampleFroxel(uv, t, light, transmittance);
                }
                else if (t > start)
                {
                    EarthIntegrateScattering(origin, direction, start, t, 12, light, transmittance);
                }
                color = color * (1.0 - cloud.a) + cloud.a * (light * _EarthAtmSun.w + transmittance * cloud.rgb);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float3 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                // このカメラの大気の値が無ければ、何も足しません(根拠のない空を描かない)。
                if (_EarthAtmCamera.w < 0.5)
                {
                    return half4(scene, 1);
                }
                float rawDepth = SAMPLE_TEXTURE2D_X(_EarthSkyDepth, sampler_PointClamp, uv).r;
                bool sky = EarthIsSkyDepth(rawDepth);

                float3 direction = EarthViewDirection(uv);
                float distanceKm = 1e9;
                if (!sky)
                {
                    float3 physical = EarthPhysicalCameraRelative(uv, rawDepth);
                    direction = EarthWorldToBody(normalize(physical));
                    distanceKm = length(physical) * 0.001;
                }

                float3 origin = _EarthAtmCamera.xyz;
                float3 sun = normalize(_EarthAtmSun.xyz);
                if (_EarthSkyDebug > 0.5 && _EarthSkyDebug < 1.5) return half4(direction * 0.5 + 0.5, 1);
                if (_EarthSkyDebug > 1.5 && _EarthSkyDebug < 2.5) return half4(saturate(log10(max(distanceKm, 1e-4)) / 5 + 0.5).xxx, 1);
                if (_EarthSkyDebug > 2.5 && _EarthSkyDebug < 3.5) return half4(sky ? 1 : 0, sky ? 0 : 1, 0, 1);
                // 診断 11: 立体の雲の動き(前のフレームからの画面上のずれ)の大きさ × 50 を赤で。止まったカメラでは 0 になるはず。
                // 緑 = 雲までの距離が入っている(0.5)、青 = 値が数でない(NaN。黒に見えて合格と取り違えないため)。
                if (_EarthSkyDebug > 10.5 && _EarthSkyDebug < 11.5)
                {
                    float4 m = SAMPLE_TEXTURE2D_LOD(_EarthCloudVolumeMotion, sampler_PointClamp, uv, 0);
                    bool bad = any(isnan(m)) || any(isinf(m));
                    return half4(bad ? 0 : saturate(length(m.xy) * 50), !bad && m.z > 0 ? 0.5 : 0, bad ? 1 : 0, 1);
                }
                // 診断 12: 再投影に使う行列(_EarthCloudViewProjection)で、この画素の視線を画面へ写し直したずれ × 1000。黒なら向きの取り決めが合っている。
                if (_EarthSkyDebug > 11.5 && _EarthSkyDebug < 12.5)
                {
                    float3 world = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP) - _WorldSpaceCameraPos;
                    float2 back = ComputeNormalizedDeviceCoordinates(world, _EarthCloudViewProjection);
                    bool bad = any(isnan(back)) || any(isinf(back));
                    float w = mul(_EarthCloudViewProjection, float4(world, 1)).w;
                    // 赤 = ずれ × 1000(0 なら合っている)、緑 = 行列で前方に写った(0.5。行列が空なら 0)、青 = 数でない(NaN)。
                    return half4(bad ? 0 : saturate((abs(back.x - uv.x) + abs(back.y - uv.y)) * 1000), w > 0 ? 0.5 : 0, bad ? 1 : 0, 1);
                }
                float mu = dot(direction, sun);
                float2 top = EarthRaySphere(origin, direction, _EarthAtmPlanet.y);
                float2 ground = EarthRaySphere(origin, direction, _EarthAtmPlanet.x);
                // 診断 6: 深度から戻した距離 ÷ 球との解析交点の距離を、帯の色で出す(赤 < 0.5、黄 0.5〜0.9、緑 0.9〜1.1、青 > 1.1)。
                if (_EarthSkyDebug > 5.5 && _EarthSkyDebug < 6.5)
                {
                    if (sky || ground.x <= 0) return half4(0, 0, 0, 1);
                    float ratio = distanceKm / ground.x;
                    if (ratio < 0.5) return half4(1, 0, 0, 1);
                    if (ratio < 0.9) return half4(1, 1, 0, 1);
                    if (ratio < 1.1) return half4(0, 1, 0, 1);
                    return half4(0, 0, 1, 1);
                }
                if (!sky && distanceKm > _EarthAtmPlanet.w)
                {
                    // 遠くの地面は、深度から戻した距離の代わりに球との解析交点を使う。球の半径は、当たった所の標高の格子(約 50 km の平均)の分だけ上げる。
                    // 海面の球のままでは、高原(チベット 約 5 km)の上で視線が地面の下の濃い空気まで伸び、20 km より先が白〜桃色の霞に覆われた。
                    float groundKm = EarthGroundBasisMeters(normalize(origin + direction * distanceKm), 2.0) * 0.001;
                    float2 raised = EarthRaySphere(origin, direction, _EarthAtmPlanet.x + max(groundKm, 0.0));
                    if (raised.x > 0)
                    {
                        distanceKm = raised.x;
                    }
                    else if (ground.x > 0)
                    {
                        distanceKm = ground.x;
                    }
                }
                bool inside = length(origin) < _EarthAtmPlanet.y;
                bool froxel = inside && _EarthSkyDebug < 8.5;

                float3 color = scene;
                float3 sunT = EarthSunTransmittance(origin, sun);
                if (sky && inside)
                {
                    // 大気の中から見た空は SkyView LUT(カメラ位置で毎フレーム生成)から引きます。
                    // 背景(星空)は視線方向の大気上端までの透過率で減衰させます。
                    float3 skyRadiance = EarthSampleSkyView(direction) * _EarthAtmSun.w;
                    color = scene * EarthSunTransmittance(origin, direction) * EarthBackgroundVisibility(skyRadiance) + skyRadiance;
                }
                else if (top.y > 0)
                {
                    float start = max(top.x, 0);
                    float end = top.y;
                    if (ground.x > 0) end = min(end, ground.x);
                    if (!sky) end = min(end, distanceKm);
                    if (end > start)
                    {
                        float3 light, transmittance;
                        if (!sky && froxel && distanceKm <= EARTH_FROXEL_MAX_KM)
                        {
                            EarthSampleFroxel(uv, distanceKm, light, transmittance);
                        }
                        else
                        {
                            EarthIntegrateScattering(origin, direction, start, end, ViewSteps, light, transmittance);
                        }
                        float3 inscatter = light * _EarthAtmSun.w;
                        if (sky)
                        {
                            transmittance *= EarthBackgroundVisibility(inscatter);
                        }
                        color = scene * transmittance + inscatter;
                    }
                }
                // 太陽円盤(視半径約 0.27 度)。地球に隠れていなければ、カメラから太陽への透過率を掛けて描きます。
                if (sky && mu > 0.99998 && ground.x < 0)
                {
                    color += sunT * _EarthAtmSun.w * 4;
                }
                // 谷の霞と光の筋(R4。EarthHaze.hlsl)。地面までか、空なら 40 km まで。
                if (inside)
                {
                    float hazeEnd = sky ? EARTH_HAZE_MAX_KM : distanceKm;
                    if (ground.x > 0) hazeEnd = min(hazeEnd, ground.x);
                    float3 hazeLight;
                    float hazeTransmittance;
                    EarthIntegrateHaze(origin, direction, hazeEnd, sun, EarthHazeJitter(uv * _ScreenParams.xy), hazeLight, hazeTransmittance);
                    color = color * hazeTransmittance + hazeLight;
                }
                // 雲。殻の絵と立体の絵を、立体の重み(_EarthCloudParams.z、VO の段の切替で 0.5 秒かけて動く)で混ぜます。
                if (EarthCloudsEnabled())
                {
                    float volumeWeight = _EarthCloudParams.z;
                    float3 withShell = color;
                    float3 withVolume = color;
                    // 殻の雲。形状のある画素より手前にあるときだけ重ねます。
                    if (volumeWeight < 1.0)
                    {
                        float sceneDistance = 1e9;
                        if (!sky) sceneDistance = distanceKm;
                        if (ground.x > 0) sceneDistance = min(sceneDistance, ground.x);
                        float tShell = EarthShellDistance(origin, direction, EARTH_CLOUD_SHELL_KM);
                        if (tShell > 0 && tShell < sceneDistance)
                        {
                            float3 p = origin + direction * tShell;
                            // 殻の交点での 1 画素の広さ(km)。画角は投影行列から求めます。斜めに当たるほど、殻の上では広くなります。
                            float pixelAngle = 2.0 / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
                            float pixelKm = tShell * pixelAngle / max(abs(dot(direction, normalize(p))), 0.2);
                            float depth = EarthCloudShellOpticalDepth(p, pixelKm);
                            float4 cloud = EarthShadeCloudShell(p, direction, depth);
                            EarthApplyCloudLayer(withShell, origin, direction, max(top.x, 0), tShell, cloud, uv, froxel);
                        }
                    }
                    // 立体の雲(Pass 2 で積分し、Pass 3 で履歴と混ぜた結果を拡大して重ねる)。形状より奥の雲は Pass 2 が積分を止めています。
                    if (volumeWeight > 0.0)
                    {
                        float4 volume = SAMPLE_TEXTURE2D_LOD(_EarthCloudVolume, sampler_LinearClamp, uv, 0);
                        if (volume.a > 0.001)
                        {
                            float cloudKm = SAMPLE_TEXTURE2D_LOD(_EarthCloudVolumeMotion, sampler_LinearClamp, uv, 0).z;
                            EarthApplyCloudLayer(withVolume, origin, direction, max(top.x, 0), cloudKm, float4(volume.rgb / volume.a, volume.a), uv, froxel);
                        }
                    }
                    color = lerp(withShell, withVolume, volumeWeight);
                }
                // 大気の重み(VO の段の切替で 0.5 秒かけて動く)。0 に向かう間は、大気を足す前の色へ近づけます。
                // 最後に露出を掛けます(EarthExposureLog2。画面の明るさに合わせて動く。宇宙では 1 倍の固定)。
                return half4(lerp(scene, color, _EarthSkyBlend.x) * exp2(EarthExposureLog2()), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "EarthSkyFroxel"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragFroxel
            #pragma target 4.5

            static const int FroxelSteps = 32;

            struct FroxelOutput
            {
                float4 inscatter : SV_Target0;
                float4 transmittance : SV_Target1;
            };

            // アトラスの 1 画素 = 画面の格子点(uv は合成パスと同じ向き)と 1 つの奥行きの段です。カメラからその距離までを積分します。
            FroxelOutput FragFroxel(Varyings input)
            {
                int2 texel = int2(input.positionCS.xy);
                int slice = (texel.y / EARTH_FROXEL_SIZE) * 8 + texel.x / EARTH_FROXEL_SIZE;
                float2 uv = (float2(texel % EARTH_FROXEL_SIZE) + 0.5) / EARTH_FROXEL_SIZE;
                float3 direction = EarthViewDirection(uv);
                float3 origin = _EarthAtmCamera.xyz;
                float2 top = EarthRaySphere(origin, direction, _EarthAtmPlanet.y);
                float2 ground = EarthRaySphere(origin, direction, _EarthAtmPlanet.x);
                float start = max(top.x, 0);
                float end = min(top.y, EarthFroxelDistance(slice));
                if (ground.x > 0) end = min(end, ground.x);
                float3 light = 0;
                float3 transmittance = 1;
                if (end > start)
                {
                    EarthIntegrateScattering(origin, direction, start, end, FroxelSteps, light, transmittance);
                }
                FroxelOutput o;
                o.inscatter = float4(light, 1);
                o.transmittance = float4(transmittance, 1);
                return o;
            }
            ENDHLSL
        }

        Pass
        {
            Name "EarthCloudVolume"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragCloud
            #pragma target 4.5

            // 描画先(半分の解像度)の大きさ(幅、高さ、1/幅、1/高さ)。EarthSkyRenderer が渡します。
            float4 _EarthCloudVolumeSize;

            struct CloudOutput
            {
                float4 cloud : SV_Target0;
                float4 motion : SV_Target1;
            };

            // 半分の解像度の 1 画素ごとに、視線に沿って立体の雲を積分します。形状(地表)より奥は積分しません。
            // 2 つ目の描画先は動き: xy = 今の画面の位置 − 前のフレームでの位置(uv)、z = 雲までの距離(km)、w = 不透明度。
            CloudOutput FragCloud(Varyings input)
            {
                float2 uv = input.positionCS.xy * _EarthCloudVolumeSize.zw;
                CloudOutput o;
                o.cloud = 0;
                o.motion = 0;
                if (_EarthAtmCamera.w < 0.5 || _EarthCloudParams.z <= 0.0)
                {
                    return o;
                }
                float rawDepth = SAMPLE_TEXTURE2D_X_LOD(_EarthSkyDepth, sampler_PointClamp, uv, 0).r;
                float3 direction = EarthViewDirection(uv);
                float maxT = 1e9;
                if (!EarthIsSkyDepth(rawDepth))
                {
                    float3 physical = EarthPhysicalCameraRelative(uv, rawDepth);
                    direction = EarthWorldToBody(normalize(physical));
                    maxT = length(physical) * 0.001;
                }
                float3 origin = _EarthAtmCamera.xyz;
                float2 ground = EarthRaySphere(origin, direction, _EarthAtmPlanet.x);
                // 遠くの地表(解析交点の距離より先)は、合成と同じく球との交点の距離に置き換えます。
                // (小さい方を取ると、深度から戻した距離の誤差(1,500 km 先で十数 km。雲の層より厚い)で雲が切れる画素ができ、陸の上に格子の線が出た)
                if (ground.x > 0 && maxT > _EarthAtmPlanet.w)
                {
                    maxT = ground.x;
                }
                // 1 画素の角度(描画先の解像度)と、画素ごとの揺らぎ(段の縞を隠す。Interleaved Gradient Noise)。
                // 揺らぎはフレームごとにずらし、Pass 3 が履歴と混ぜて平均します。
                float pixelAngle = 2.0 / (abs(UNITY_MATRIX_P._m11) * _EarthCloudVolumeSize.y);
                float2 jitterPixel = input.positionCS.xy + 5.588238 * fmod(_EarthCloudPreviousEye.w, 64.0);
                float jitter = frac(52.9829189 * frac(dot(jitterPixel, float2(0.06711056, 0.00583715))));
                float depthKm;
                o.cloud = EarthMarchCloudVolume(origin, direction, maxT, pixelAngle, jitter, depthKm);
                // 雲の点(雲が無ければ積分の終わりの点、雲の層に当たらなければ 1 万 km 先)を、前の目の位置から見た向きにして、前の行列で画面へ写します。
                float reprojectKm = depthKm > 0.0 ? depthKm : 1.0e4;
                float3 previousDirection = EarthBodyToWorld(origin + direction * reprojectKm - _EarthCloudPreviousEye.xyz);
                float4 previousClip = mul(_EarthCloudPreviousViewProjection, float4(previousDirection, 1));
                float2 velocity = 0;
                if (previousClip.w > 0)
                {
                    float2 previousUv = ComputeNormalizedDeviceCoordinates(previousDirection, _EarthCloudPreviousViewProjection);
                    velocity = uv - previousUv;
                }
                o.motion = float4(velocity, depthKm, o.cloud.a);
                return o;
            }
            ENDHLSL
        }

        Pass
        {
            Name "EarthCloudResolve"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragResolve
            #pragma target 4.5

            float4 _EarthCloudVolumeSize;
            TEXTURE2D(_EarthCloudCurrent);
            TEXTURE2D(_EarthCloudCurrentMotion);
            TEXTURE2D(_EarthCloudHistory);
            TEXTURE2D(_EarthCloudHistoryMotion);
            // x: 履歴を使えるか(1 / 0)。y: 履歴の重み(0〜1)。
            float4 _EarthCloudResolveParams;

            struct ResolveOutput
            {
                float4 cloud : SV_Target0;
                float4 motion : SV_Target1;
            };

            // 今のフレームの雲を、前のフレームの位置の履歴と混ぜます(揺らぎの粒を平均して消す)。
            // 履歴は、周り 3x3 の今の値の範囲に制限します(動いた所の残像を残さない)。
            // 画面の外・雲までの距離が大きく違う・不透明度が大きく違う所では、履歴を使いません。
            ResolveOutput FragResolve(Varyings input)
            {
                float2 uv = input.positionCS.xy * _EarthCloudVolumeSize.zw;
                float4 current = SAMPLE_TEXTURE2D_LOD(_EarthCloudCurrent, sampler_PointClamp, uv, 0);
                float4 motion = SAMPLE_TEXTURE2D_LOD(_EarthCloudCurrentMotion, sampler_PointClamp, uv, 0);
                float2 previousUv = uv - motion.xy;
                bool valid = _EarthCloudResolveParams.x > 0.5 && all(previousUv >= 0) && all(previousUv <= 1);
                float4 oldMotion = motion;
                if (valid)
                {
                    oldMotion = SAMPLE_TEXTURE2D_LOD(_EarthCloudHistoryMotion, sampler_PointClamp, previousUv, 0);
                    if (abs(oldMotion.z - motion.z) > max(0.5, motion.z * 0.15) || abs(oldMotion.w - motion.w) > 0.5)
                    {
                        valid = false;
                    }
                }
                ResolveOutput o;
                o.cloud = current;
                o.motion = motion;
                if (valid)
                {
                    float4 lo = current;
                    float4 hi = current;
                    for (int y = -1; y <= 1; y++)
                    {
                        for (int x = -1; x <= 1; x++)
                        {
                            float4 c = SAMPLE_TEXTURE2D_LOD(_EarthCloudCurrent, sampler_PointClamp, uv + float2(x, y) * _EarthCloudVolumeSize.zw, 0);
                            lo = min(lo, c);
                            hi = max(hi, c);
                        }
                    }
                    float4 old = clamp(SAMPLE_TEXTURE2D_LOD(_EarthCloudHistory, sampler_LinearClamp, previousUv, 0), lo, hi);
                    o.cloud = lerp(current, old, _EarthCloudResolveParams.y);
                    // 雲までの距離も混ぜます(合成の手前の大気がちらつかない)。
                    o.motion.z = lerp(motion.z, oldMotion.z, _EarthCloudResolveParams.y);
                }
                return o;
            }
            ENDHLSL
        }

        Pass
        {
            // 自動露出の測定(1x1 へ描く)。合成(Pass 0)の後の画面を読み、そのフレームで掛けた露出で割って、露出を掛ける前の明るさに戻します。
            // 画面を 32x18 の点で読み、明るさの対数を平均します(真ん中を重く、四隅は半分の重み)。空の明るい画素や太陽に引っぱられにくくするためです。
            // 目標の露出は「対数平均の明るさ × 露出 = 目標(_EarthSkyBlend.z)」となる値で、高度で決まる下限と上限に収め、少しずつ寄せます(人の目が慣れるのと同じ)。
            Name "EarthExposure"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragExposure
            #pragma target 4.5

            float FragExposure(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float previous = EarthExposureLog2();
                float inverse = exp2(-previous);
                float sum = 0;
                float weightSum = 0;
                [loop] for (int y = 0; y < 18; y++)
                {
                    [loop] for (int x = 0; x < 32; x++)
                    {
                        float2 uv = (float2(x, y) + 0.5) / float2(32, 18);
                        float3 c = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
                        float luminance = dot(c, float3(0.2126, 0.7152, 0.0722)) * inverse;
                        float2 d = uv * 2.0 - 1.0;
                        float weight = 1.0 - 0.25 * dot(d, d);
                        sum += weight * log2(max(luminance, 1.0e-5));
                        weightSum += weight;
                    }
                }
                float target = clamp(_EarthSkyBlend.z - sum / weightSum, _EarthExposureParams.x, _EarthExposureParams.y);
                return lerp(previous, target, _EarthExposureParams.z);
            }
            ENDHLSL
        }
    }
}
