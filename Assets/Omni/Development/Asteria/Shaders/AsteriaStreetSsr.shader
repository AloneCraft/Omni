// 夜の通りの床の画面空間の反射（実験 E2。Docs/Plans/AsteriaNightStreet.md「E2 の結果」）。不透明描画と大気の合成の後に全画面で 1 回描きます（AsteriaStreetSsr）。
// URP 標準の SSR は使いません（URP_SCREEN_SPACE_REFLECTION が未定義で、Radial の写像後の深度・法線を線形の透視として読むため）。
//
// 方式（Radial の契約: 自己中心の Radial は視線の向きを保つので、物理空間のまっすぐな光線は画面上でも透視投影の直線になる）:
//  - 床の画素: 視線と通りの床の平面の交点（物理のカメラ相対、天体座標の軸）。次の 2 つを両方満たす画素だけを床とみなす。
//      (1) Stencil の印（床の材質が立て、壁と導線の発光の帯の材質が消す bit。AsteriaStreetStrip.FloorStencilBit）。床の上 3 cm に貼った発光の帯は、深度では距離に依らず床と分けられない（視線が浅いほど差が距離に比例して開く）ので、画素ごとの印で除く。
//      (2) 深度バッファから物理へ戻した距離（OmniRadialScreenToPhysicalCameraRelative）が合う（印を書かない物が床の上に描かれた画素を除く）。
//  - 反射の光線 P + t R を画面上の直線として等間隔（画素）に進み、各点の「光線の写像後の深度」（OmniRadialScreenToMappedCameraRelative → VP）と深度バッファを比べる。
//    当たり候補は二分探索で詰め、物理の距離で厚さを確かめる。床の高さ（端点が床の上 0.25 m 以内）への当たりは採らない。
//    当たらず光線が画面の外・光線の最大の長さの先へ抜けるときは、終点の画素の色を映す（空の画素なら、画面の上の方の空の平均）。
//  - 当たりの色は、色バッファ（不透明 + 大気の合成後）の同じ画素。反射 = Fresnel × 当たりの色。
//  - 床の高さの光源（床に貼り付いた誘導線・破線）の鏡面は、いつも解析の式（AsteriaLineLights。見える発光と同じ値）で足す。床に貼り付いた発光は反射の光線が掠めて、当たる・外れるを繰り返すため。
//    それ以外の光源の鏡面は、当たりの寄与が全部でない画素（外れ・画面の縁・粗い板）だけ解析の式で足す（もっともらしい色を推測で足さない）。
// 自己中心でない Radial（Observer = 目の差分 _OmniRadialCamera_EyeRelative が 0 でない、表示残差つき・比較用の state.z != 0）では向きが保たれないので、光線を進めず解析の鏡面だけを足す。
// Radial 無効（_OmniRadialCamera_State.x = 0）では何も足さない（forward も光を足さない Fail Closed）。自己中心 = state.z = 0 かつ EyeRelative.xyz = 0。
// 診断（_StreetSsrParams.w）: 1 = 当たりの種類、2 = 反射だけ、3 = 解析の鏡面だけ、4 = 床の mask（印と深度の両方。導線の帯は黒）、5 = 床の位置の誤差、6 = 段数、7 = 当たりの uv、8〜11 = 費用の切り分け、12 = 床の画素の印（Stencil）だけ。
// 線光源の診断（_AsteriaLineLightsParams.y。street:debug:1〜8）の間は何も足さない（診断は forward だけの結果。AsteriaStreetSsr もその間はパスを足さない）。
Shader "Hidden/Omni/Asteria/StreetSsr"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "StreetSsr"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialScreenSpace.hlsl"
            #define ASTERIA_LINE_LIGHTS_NO_DEBUG
            #include "Assets/Omni/Development/Asteria/Shaders/Common/AsteriaLineLights.hlsl"
            #include "Assets/Omni/Development/Asteria/Shaders/Common/AsteriaStreetSsrMath.hlsl"

            // カメラの深度アタッチメント（Radial の写像後深度）。AsteriaStreetSsr がパスごとに渡します。
            TEXTURE2D_X_FLOAT(_StreetSsrDepth);
            // 床の画素の印（Stencil。AsteriaStreetSsr の 1 つ目のパス StreetSsrFloorMask が描く。1 = 床の材質が書いた画素）
            TEXTURE2D_X(_StreetSsrFloorMask);
            // 主星の色の a は露出（forward の出力 color × _AsteriaSunColor.a と同じ）
            float4 _AsteriaSunColor;
            // z = 人工の灯り全体の倍率（目の順応の補償。AsteriaLightsExposure）
            float4 _AsteriaLandmarkGlow;
            // x = 段数の上限、y = 光線の最大の長さ（m）、z = 厚さ（m）、w = 診断（0 = 通常）
            float4 _StreetSsrParams;
            // x = 床の半幅（m）、y = 床の長さ（m）、z = 床の材質の粗さ（むらを使わないとき）、w = 床の位置の許容（相対）
            float4 _StreetSsrFloor;

            static const int SsrRefineSteps = 6;

            // 物理のカメラ相対の位置 → 画面の uv（向きが保たれるので、写像せず透視投影でよい）
            float2 SsrUv(float3 physical)
            {
                return ComputeNormalizedDeviceCoordinatesWithZ(physical + _WorldSpaceCameraPos, UNITY_MATRIX_VP).xy;
            }

            // 物理のカメラ相対の位置 → 深度バッファの値（Radial の写像後の位置を投影した値。フラグメントが書く値と同じ規約）
            float SsrDeviceDepth(float3 physical)
            {
                float3 mapped = OmniRadialScreenToMappedCameraRelative(physical);
                return ComputeNormalizedDeviceCoordinatesWithZ(mapped + _WorldSpaceCameraPos, UNITY_MATRIX_VP).z;
            }

            float SsrSceneDepth(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X(_StreetSsrDepth, sampler_PointClamp, uv).r;
            }

            bool SsrIsSky(float rawDepth)
            {
                #if UNITY_REVERSED_Z
                return rawDepth <= 1e-7;
                #else
                return rawDepth >= 1.0 - 1e-7;
                #endif
            }

            // 深度バッファの画素の位置（物理のカメラ相対）
            float3 SsrScenePhysical(float2 uv, float rawDepth)
            {
                float3 mapped = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP) - _WorldSpaceCameraPos;
                return OmniRadialScreenToPhysicalCameraRelative(mapped);
            }

            struct SsrRay
            {
                float3 start;
                float3 direction;
                float rayLength;   // 光線の長さ（m）
                float w0;       // 始点・終点の視点からの奥行き（物理、m。正）
                float w1;
                float2 uv0;
                float2 uv1;
            };

            // 画面上の線形の媒介変数 s（0 = 始点、1 = 終点）に対する、光線の長さ方向の位置 t（m。透視の補正つき。式は AsteriaStreetSsrMath.hlsl。GPU の試験が同じ関数を検証する）
            float SsrRayT(SsrRay ray, float s)
            {
                return AsteriaStreetSsrRayT(ray.w0, ray.w1, ray.rayLength, s);
            }

            // 光線の点が、深度バッファの面より奥か（当たりの候補）。uv・光線の位置・深度バッファの値を返す。
            bool SsrBehind(SsrRay ray, float s, out float2 uv, out float t, out float sceneRaw)
            {
                t = SsrRayT(ray, s);
                float3 p = ray.start + ray.direction * t;
                uv = lerp(ray.uv0, ray.uv1, s);
                sceneRaw = SsrSceneDepth(uv);
                float rayDepth = SsrDeviceDepth(p);
                #if UNITY_REVERSED_Z
                return sceneRaw > rayDepth;
                #else
                return sceneRaw < rayDepth;
                #endif
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float3 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv).rgb;
                int debug = (int)(_StreetSsrParams.w + 0.5);
                float3 black = 0.0;
                // 線光源の診断の表示（street:debug:1〜8）は forward だけの結果にする。パスを足さない AsteriaStreetSsr（BeginCamera の DebugMode 判定）が主で、これは足されてしまったときの備え。
// ただしパスが記録されると _AsteriaStreetSsr.x = 1 になり forward は床の鏡面を足さないので、この経路では床の鏡面が欠ける（通常は到達しない）。
                // 精度の検査値（4〜8）へ鏡面を足すと値が壊れ、拡散だけ・鏡面だけの表示（1〜3）へは床の鏡面が混ざる。
                if (_AsteriaLineLightsParams.y > 0.5) { return half4(scene, 1); }
                // 床の画素の印だけを見る診断
                if (debug == 12) { return half4(SAMPLE_TEXTURE2D_X(_StreetSsrFloorMask, sampler_PointClamp, uv).r.xxx, 1); }
                // 費用の切り分け（診断 8 = 複製と全画面の描画だけ、9 = 床の mask の判定まで）
                if (debug == 8) { return half4(scene, 1); }
                // 自己中心でない Radial（Observer など。向きが保たれない）では光線を進めず、解析の鏡面だけを足す（weight = 0）。
                bool egocentric = abs(_OmniRadialCamera_State.z) < 0.5 && dot(_OmniRadialCamera_EyeRelative.xyz, _OmniRadialCamera_EyeRelative.xyz) < 1e-12;
                // Radial 無効・光源が無い（床の位置の基準が無い）ときは何も足さない（forward も光を足さない Fail Closed）。
                if (!OmniRadialScreenEnabled() || _AsteriaLineLightsParams.x < 0.5)
                {
                    return half4(debug > 0 ? black : scene, 1);
                }
                // 床の画素の物理の位置（カメラ相対、天体座標の軸）。自己中心の Radial は視線の向きが保たれるので、視線と床の平面（通りの局所 Y = 0）の交点を正本にする
                // （深度の量子化に依らず、線光源の端点と同じ精度で床の位置が決まる）。通りの外の画素は、深度を読まずにここで終える（画面の 6 割以上の画素の費用を抑える）。
                // 自己中心でないときは、深度バッファの位置を物理へ戻した値を使う。
                float3 up = normalize(_AsteriaStreetCol1.xyz);
                float3 originRel = _AsteriaStreetOriginRel.xyz;
                float3 viewDirection = 0.0;
                float3 position = 0.0;
                float rawDepth = 0.0;
                float3 scenePhysical = 0.0;
                if (egocentric)
                {
                    float3 nearWorld = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
                    viewDirection = normalize(nearWorld - _WorldSpaceCameraPos);
                    float denominator = dot(up, viewDirection);
                    float distanceToFloor = denominator < -1e-4 ? dot(up, originRel) / denominator : -1.0;
                    if (distanceToFloor <= 0.0)
                    {
                        return half4(debug > 0 ? black : scene, 1);
                    }
                    position = viewDirection * distanceToFloor;
                    float3 planeOffset = position - originRel;
                    if (abs(dot(_AsteriaStreetCol0.xyz, planeOffset)) > _StreetSsrFloor.x || dot(_AsteriaStreetCol2.xyz, planeOffset) < 0.0 || dot(_AsteriaStreetCol2.xyz, planeOffset) > _StreetSsrFloor.y)
                    {
                        return half4(debug > 0 ? black : scene, 1);
                    }
                    rawDepth = SsrSceneDepth(uv);
                    if (SsrIsSky(rawDepth))
                    {
                        return half4(debug > 0 ? black : scene, 1);
                    }
                    scenePhysical = SsrScenePhysical(uv, rawDepth);
                }
                else
                {
                    rawDepth = SsrSceneDepth(uv);
                    if (SsrIsSky(rawDepth))
                    {
                        return half4(debug > 0 ? black : scene, 1);
                    }
                    scenePhysical = SsrScenePhysical(uv, rawDepth);
                    position = scenePhysical;
                    viewDirection = normalize(scenePhysical);
                }
                float3 offset = position - originRel;
                float3 local = float3(dot(_AsteriaStreetCol0.xyz, offset), dot(up, offset), dot(_AsteriaStreetCol2.xyz, offset));
                bool insideStrip = abs(local.x) <= _StreetSsrFloor.x && local.z >= 0.0 && local.z <= _StreetSsrFloor.y;
                float distanceToPoint = length(position);
                // 深度バッファの面が、この床の点か（壁・機械・ribbon の手前の物は、距離が合わない）。
                // 自己中心では「深度から戻した距離 − 床の平面の交点の距離」、そうでなければ「床の平面からの高さ」。
                float depthError = egocentric ? length(scenePhysical) - distanceToPoint : local.y;
                float tolerance = _StreetSsrFloor.w * distanceToPoint + 0.05;
                if (debug == 5)
                {
                    // 床の位置の誤差。0.5 = 誤差 0、1 m あたり 5 の傾き（±0.1 m が 0〜1）
                    return half4(insideStrip ? (0.5 + depthError * 5.0).xxx : black, 1);
                }
                if (!insideStrip || abs(depthError) > tolerance || abs(local.y) > tolerance)
                {
                    return half4(debug > 0 ? black : scene, 1);
                }
                // 床の上 3 cm の導線の発光の帯（視線が浅いと、距離の差が許容に収まって上の深度の判定を通る）は、forward も線光源を足さない（part.y >= 0.5）ので、ここでも足さない（SSR の有無で帯の明るさを変えない）。
                // 画素ごとの印（床の材質が書いた Stencil の bit。帯の材質は消す）で分ける。
                if (SAMPLE_TEXTURE2D_X(_StreetSsrFloorMask, sampler_PointClamp, uv).r < 0.5)
                {
                    return half4(debug > 0 ? black : scene, 1);
                }
                if (debug == 4)
                {
                    return half4(1.0, 1.0, 1.0, 1);
                }
                if (debug == 9) { return half4(scene, 1); }

                float3 normal = up;
                float3 toCamera = -viewDirection;
                float fresnel = 0.04 + 0.96 * pow(1.0 - saturate(dot(normal, toCamera)), 5.0);
                float roughness = AsteriaStreetFloorRoughness(local.xz, _StreetSsrFloor.z);
                // forward が足さなかった線光源の鏡面（見える発光と同じ値から作る解析の式）。当たらない画素の反射。
                // 床の高さの光源（床に貼り付いた発光）は、いつも解析の鏡面で足す。それ以外の光源は、反射の当たりがあれば当たりの色、なければ解析の鏡面（下で、当たりが確かでないときだけ求める）。
                float3 lightScale = fresnel * _AsteriaLandmarkGlow.z * _AsteriaSunColor.a;
                float3 analyticFloor = debug == 11 ? 0.0 : AsteriaLineLightsSplit(position, normal, toCamera, roughness, 1).specularFloor * lightScale;
                float3 analytic = 0.0;
                if (debug == 10) { return half4(scene + analyticFloor, 1); }

                // 反射の光線（物理）。始点は床から少し浮かせる。
                float3 reflected = reflect(viewDirection, normal);
                SsrRay ray;
                ray.start = position + normal * 0.001;
                ray.direction = reflected;
                ray.rayLength = _StreetSsrParams.y;
                ray.w0 = -dot(_OmniRadialCamera_ViewRow2.xyz, ray.start);
                float directionDepth = -dot(_OmniRadialCamera_ViewRow2.xyz, reflected);
                // カメラの方へ向かう光線は、視点の平面（奥行き 0.3 m）の手前まで
                if (directionDepth < 0.0)
                {
                    ray.rayLength = min(ray.rayLength, (ray.w0 - 0.3) / -directionDepth);
                }
                ray.rayLength = max(ray.rayLength, 1e-3);
                float3 endPoint = ray.start + reflected * ray.rayLength;
                ray.w1 = -dot(_OmniRadialCamera_ViewRow2.xyz, endPoint);
                ray.uv0 = SsrUv(ray.start);
                ray.uv1 = SsrUv(endPoint);

                // 画面の中だけを進む（終点の uv が画面外なら、画面の縁で打ち切る）
                float2 delta = ray.uv1 - ray.uv0;
                float sEnd = 1.0;
                if (delta.x > 1e-6) { sEnd = min(sEnd, (1.0 - ray.uv0.x) / delta.x); }
                if (delta.x < -1e-6) { sEnd = min(sEnd, (0.0 - ray.uv0.x) / delta.x); }
                if (delta.y > 1e-6) { sEnd = min(sEnd, (1.0 - ray.uv0.y) / delta.y); }
                if (delta.y < -1e-6) { sEnd = min(sEnd, (0.0 - ray.uv0.y) / delta.y); }
                sEnd = max(sEnd, 0.0);
                float pixelLength = length(delta * sEnd * _ScreenParams.xy);
                int stepCount = (int)clamp(ceil(pixelLength / 2.0), 1.0, _StreetSsrParams.x);

                bool hit = false;
                float2 hitUv = 0.0;
                float sPrev = 0.0;
                int used = 0;
                [loop]
                for (int i = 1; i <= stepCount; i++)
                {
                    used = i;
                    float s = sEnd * (float)i / (float)stepCount;
                    float2 candidateUv;
                    float candidateT;
                    float candidateRaw;
                    if (SsrBehind(ray, s, candidateUv, candidateT, candidateRaw))
                    {
                        float lo = sPrev;
                        float hi = s;
                        [unroll]
                        for (int j = 0; j < SsrRefineSteps; j++)
                        {
                            float mid = 0.5 * (lo + hi);
                            float2 midUv;
                            float midT;
                            float midRaw;
                            if (SsrBehind(ray, mid, midUv, midT, midRaw)) { hi = mid; } else { lo = mid; }
                        }
                        float2 refinedUv;
                        float refinedT;
                        float refinedRaw;
                        // 二分探索の区間 [lo, hi]（lo = 面の手前、hi = 面の奥）の中点（hi を採ると、当たりの位置が光線の進む向きへ偏る）
                        SsrBehind(ray, 0.5 * (lo + hi), refinedUv, refinedT, refinedRaw);
                        // 厚さ: 光線が面より奥にいる距離が厚さ以内（それ以上奥なら、面の向こうを通り抜けた = 手前の細い物の陰）
                        float3 refinedScene = SsrScenePhysical(refinedUv, refinedRaw);
                        float3 refinedPoint = ray.start + ray.direction * refinedT;
                        float rayDistance = length(refinedPoint);
                        float behindBy = rayDistance - length(refinedScene);
                        // 床の高さ（床に貼り付いた発光を含む）への当たりは採らない（解析の鏡面が受け持つ）
                        float hitHeight = dot(up, refinedPoint - originRel);
                        if (behindBy <= _StreetSsrParams.z + 0.03 * rayDistance && hitHeight > AsteriaLineLightFloorHeight)
                        {
                            hit = true;
                            hitUv = refinedUv;
                            break;
                        }
                    }
                    sPrev = s;
                }

                // 当たらずに抜けた光線（空、または光線の最大の長さの先にある遠い面）は、終点の画素の色を映す（その面は光線の先にある = 光線は面の手前を通り抜ける）。
                // 画面の縁で打ち切った終点は縁の近くで弱める（その先の様子が分からない）。終点が空の画素なら弱めない（空は縁まで続く）。
                bool farHit = false;
                bool endIsSky = false;
                if (!hit)
                {
                    float2 endClamped = clamp(lerp(ray.uv0, ray.uv1, sEnd), 0.001, 0.999);
                    endIsSky = SsrIsSky(SsrSceneDepth(endClamped));
                    farHit = sEnd > 0.0;
                    hitUv = endClamped;
                }

                float2 edge = abs(hitUv * 2.0 - 1.0);
                float edgeFade = 1.0 - smoothstep(0.80, 1.0, max(edge.x, edge.y));
                float weight = hit ? edgeFade : (farHit ? (endIsSky ? 1.0 : edgeFade) : 0.0);
                // 粗い面（乾いた板）は鋭い映り込みにならないので、粗さが 0.12 から 0.35 に増えるにつれて当たりの寄与を落とし、解析の鏡面（粗さでにじむ）へ寄せる
                weight *= 1.0 - smoothstep(0.12, 0.35, roughness);
                weight *= egocentric ? 1.0 : 0.0;
                float3 hitColor = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, hitUv).rgb;
                if (!hit && endIsSky)
                {
                    // 画面の縁で打ち切った空の終点は、縁の 1 行の色を列ごとに映すと縦の筋になる（反射の向きの空は画面の外）。
                    // 実験では、画面の上の方の空の画素の平均を、空の反射の代わりにする（星の点は平均で薄まる。本実装は AsteriaSkyReflection の解析の式へ置き換える）。
                    float3 sum = 0.0;
                    float count = 0.0;
                    [unroll]
                    for (int ty = 0; ty < 3; ty++)
                    {
                        [unroll]
                        for (int tx = 0; tx < 5; tx++)
                        {
                            float2 tap = float2((tx + 0.5) / 5.0, 0.04 + 0.05 * ty);
                            if (SsrIsSky(SsrSceneDepth(tap)))
                            {
                                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, tap).rgb;
                                count += 1.0;
                            }
                        }
                    }
                    hitColor = count > 0.0 ? sum / count : 0.0;
                }
                float3 ssr = fresnel * hitColor;
                // 当たりの寄与が全部のとき（weight = 1）、解析の鏡面は要らない。そうでない画素（外れ・縁・粗い板）だけ求める。
                if (weight < 0.999 || debug == 3)
                {
                    analytic = AsteriaLineLightsSplit(position, normal, toCamera, roughness, 2).specular * lightScale;
                }

                if (debug == 1)
                {
                    float3 code = hit ? float3(0.0, 1.0, 0.0) : (farHit ? (endIsSky ? float3(0.0, 0.3, 1.0) : float3(1.0, 0.0, 1.0)) : float3(1.0, 0.0, 0.0));
                    return half4(code * (hit || farHit ? max(weight, 0.15) : 1.0), 1);
                }
                if (debug == 2) { return half4(ssr * weight, 1); }
                if (debug == 3) { return half4(analytic + analyticFloor, 1); }
                if (debug == 6) { return half4((float)used / max(_StreetSsrParams.x, 1.0), 0.0, 0.0, 1); }
                if (debug == 7) { return half4(hitUv, 0.0, 1); }
                return half4(scene + analyticFloor + lerp(analytic, ssr, weight), 1);
            }
            ENDHLSL
        }

        // 床の画素の印の取り出し: 深度アタッチメント（読み取りだけ）の Stencil が床の bit（AsteriaStreetStrip.FloorStencilBit = 1）の画素を 1 にする。
        // RenderGraph は、同じ深度を「アタッチメント」と「テクスチャ」で同じパスに使えないので、メインのパスとは別に描く（R8 の全画面、費用はほぼ 0）。
        Pass
        {
            Name "StreetSsrFloorMask"
            Stencil
            {
                Ref 1
                ReadMask 1
                Comp Equal
            }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragMask
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 FragMask(Varyings input) : SV_Target
            {
                return half4(1, 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
