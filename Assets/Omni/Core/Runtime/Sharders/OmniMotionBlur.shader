// 奥行きを見るモーションブラー。タイルごとの最大の動きで標本の線を決める点は McGuire ほか 2012
// 「A Reconstruction Filter for Plausible Motion Blur」、自分の動きの線も併用する点は Guertin ほか 2014 に倣う。
//
// 考え方: 1 フレームの間(前のフレームから今まで)に、この画素に何が見えていたかを平均する。
// Motion Vector(UV/フレーム、現在 − 前回)は「今ここにある点が、前のフレームにどこにあったか」を表す。
// 標本 Y の色がこの画素 X に届くのは、X が Y の通った線分(Y の前回の位置 → Y の今の位置)の上にあるときだけ。
//
// 守ること(回る天体。SolarSystem の太陽と金星、2026-11-12):
// - 輪郭の外へ色を出さない。球の表面の点は、前のフレームでも必ず円盤の内側に映る。そのため、通った線分は輪郭を出ない。
//   動きを前へ延長する(今の位置から先へ伸ばす)と、縁の近くの表面が輪郭の外まで届いてしまう。延長はしない。
//   動きの長さだけを見て向きを見ない重みも使わない(縁に沿って滑る表面を、標本の線の向きへにじませる)。
// - 輪郭の内側へ奥の色を入れない。手前の物が動いて奥が見えていたかどうかは、今の画像だけでは回る球と
//   平行に動く物を区別できない。前のフレームの深度で、この画素が前のフレームには奥だったときだけ、奥の色を混ぜる。
//
// URP の Motion Blur は手前と奥を区別せず、速く流れる背景がほとんど動かない手前の物の色を拾って縁の外へもやを出す(2026-11-11)。
// pass 0: タイルごとの最大の動き / pass 1: 周囲 3×3 タイルの最大 / pass 2: 再構成(色を書く)。
Shader "Hidden/Omni/Motion Blur"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "RadialDepthEncoding.hlsl"

        TEXTURE2D_X(_OmniMBSource);
        TEXTURE2D_X(_OmniMBMotion);
        TEXTURE2D_X_FLOAT(_OmniMBDepth);
        // 前のフレームの深度(URP の RawDepthHistory)。無いフレームは _OmniMBHistory.x = 0。
        TEXTURE2D_X_FLOAT(_OmniMBPreviousDepth);
        TEXTURE2D(_OmniMBTile);
        // x = 強さ(シャッターの割合)、y = 動きの長さの上限(UV)、z = タイルの大きさ(画素)、w = 標本数(線ごと)。
        float4 _OmniMBParams;
        // xy = 画面の画素数、zw = タイルの数。
        float4 _OmniMBSize;
        // x > 0.5 なら前のフレームの深度が使える。
        float4 _OmniMBHistory;
        // Radial の分割投影(深度だけ写像した距離で書く)。x > 0.5 なら zw が写像後の投影の深度の行。
        float4 _RadialGlobal_SplitProjection;

        struct Varyings { float4 positionCS : SV_POSITION; };
        Varyings Vert(uint vertexID : SV_VertexID)
        {
            Varyings output;
            output.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
            return output;
        }

        // 画素が 1 フレームに動いた量(画素、現在 − 前回)。URP の Motion Blur と同じく、強さを掛けてから長さを上限で切る。
        float2 VelocityPixels(int2 pixel)
        {
            float2 velocity = LOAD_TEXTURE2D_X(_OmniMBMotion, pixel).xy * _OmniMBParams.x;
            float length2 = dot(velocity, velocity);
            if (length2 > _OmniMBParams.y * _OmniMBParams.y)
                velocity *= _OmniMBParams.y * rsqrt(length2);
            return velocity * _OmniMBSize.xy;
        }

        // 何も描かれていない画素(空)の距離。前後の判定の柔らかさ(距離の 2%)が有限のまま、どの物よりも十分に奥になる値。
        #define OMNI_MB_SKY_DEPTH 1.0e30f

        // 視点からの距離の目安(大きいほど遠い)。Radial の分割投影では写像後の距離、通常は Unity の線形の深度。
        // 無限大・NaN・負の値は空の距離にする(無限大のままだと柔らかさも無限大になり、空と物を区別できない)。
        float DecodeEyeDepth(float raw)
        {
            float depth = _RadialGlobal_SplitProjection.x > 0.5f
                ? OmniRadialDecodePerspectiveEyeDepth(raw, float4(0, 0, _RadialGlobal_SplitProjection.zw))
                : LinearEyeDepth(raw, _ZBufferParams);
            return depth > 0.0f && depth < OMNI_MB_SKY_DEPTH ? depth : OMNI_MB_SKY_DEPTH;
        }

        float EyeDepth(int2 pixel) { return DecodeEyeDepth(LOAD_TEXTURE2D_X(_OmniMBDepth, pixel).r); }

        // pass 0: タイル(大きさ K 画素)内で、最も長い動き。
        float4 TileMax(Varyings input) : SV_Target
        {
            int tile = (int)_OmniMBParams.z;
            int2 origin = (int2)input.positionCS.xy * tile;
            int2 limit = (int2)_OmniMBSize.xy - 1;
            float2 best = 0;
            float bestLength = 0;
            for (int y = 0; y < tile; y++)
            {
                for (int x = 0; x < tile; x++)
                {
                    float2 velocity = VelocityPixels(min(origin + int2(x, y), limit));
                    float length2 = dot(velocity, velocity);
                    if (length2 > bestLength) { bestLength = length2; best = velocity; }
                }
            }
            return float4(best, 0, 0);
        }

        // pass 1: 周囲 3×3 タイルの最大(動きがタイルの境目をまたいで届く分)。
        float4 NeighborMax(Varyings input) : SV_Target
        {
            int2 center = (int2)input.positionCS.xy;
            int2 limit = (int2)_OmniMBSize.zw - 1;
            float2 best = 0;
            float bestLength = 0;
            for (int y = -1; y <= 1; y++)
            {
                for (int x = -1; x <= 1; x++)
                {
                    float2 velocity = LOAD_TEXTURE2D(_OmniMBTile, clamp(center + int2(x, y), 0, limit)).xy;
                    float length2 = dot(velocity, velocity);
                    if (length2 > bestLength) { bestLength = length2; best = velocity; }
                }
            }
            return float4(best, 0, 0);
        }

        // 自分から offset(画素)だけ離れた点が、動き velocity(長さ speed)で通った線分の上に自分があるか(0〜1)。
        // 線分は「その点の前回の位置 → 今の位置」。自分はその点から見て動きと逆の側、長さ speed 以内、線からのずれ 1 画素ほど以内。
        // ずれの許容を距離の 5% だけ広げる(標本は線の上でしか取らないので、流れが少し曲がっていても拾えるように)。
        float OnPath(float2 offset, float2 velocity, float speed)
        {
            float2 direction = velocity / max(speed, 1.0e-4f);
            float along = dot(offset, direction);
            float distance = length(offset);
            float across = sqrt(max(distance * distance - along * along, 0.0f));
            return saturate(along) * saturate(speed - along) * saturate(1.5f + 0.05f * distance - across);
        }

        // 標本 1 つ分を足す。revealed は「自分の画素が前のフレームには奥だった」度合い(0〜1)。
        void Accumulate(float2 origin, float2 offset, int2 limit, float2 velocityX, float speedX, float depthX, float soft, float revealed,
            inout float3 sum, inout float weight)
        {
            int2 sample = clamp((int2)round(origin + offset), 0, limit);
            float2 velocityY = VelocityPixels(sample);
            float speedY = length(velocityY);
            float reachY = OnPath(offset, velocityY, speedY);
            // 標本が自分より奥でない度合い(同じ物か手前なら 1)。
            float front = saturate(1.0f - (EyeDepth(sample) - depthX) / soft);
            // 同じ物か手前の標本は、その標本の動きで自分へ届く分。
            // 奥の標本は、自分の物が後から来てそこを覆ったとき(前のフレームは奥だった)だけ。自分の動きの先にある奥の色も、
            // 覆う前に見えていた色の見積もりに使う(McGuire 2012 と同じ扱い)。
            float alpha = front * reachY + (1.0f - front) * revealed * max(reachY, OnPath(offset, velocityX, speedX));
            weight += alpha;
            sum += LOAD_TEXTURE2D_X(_OmniMBSource, sample).rgb * alpha;
        }

        // pass 2: 再構成。周囲で最大の動きの線(両側)と、自分の動きの線(動きの先の側)に沿って標本を拾う。
        float4 Reconstruct(Varyings input) : SV_Target
        {
            int2 pixel = (int2)input.positionCS.xy;
            int2 limit = (int2)_OmniMBSize.xy - 1;
            float4 center = LOAD_TEXTURE2D_X(_OmniMBSource, pixel);
            uint tile = (uint)_OmniMBParams.z;
            float2 neighbor = LOAD_TEXTURE2D(_OmniMBTile, min((int2)((uint2)pixel / tile), (int2)_OmniMBSize.zw - 1)).xy;
            if (dot(neighbor, neighbor) < 0.25f)
                return center;

            float2 velocityX = VelocityPixels(pixel);
            float speedX = length(velocityX);
            float depthX = EyeDepth(pixel);
            // 前後の判定の柔らかさ(距離の 2%)。写像後の距離でも相対で効くようにする。
            float soft = max(depthX * 0.02f, 1.0e-4f);
            float revealed = 0.0f;
            if (_OmniMBHistory.x > 0.5f)
                revealed = saturate((DecodeEyeDepth(LOAD_TEXTURE2D_X(_OmniMBPreviousDepth, pixel).r) - depthX) / soft - 1.0f);

            float weight = 1.0f;
            float3 sum = center.rgb;
            int count = (int)_OmniMBParams.w;
            float2 origin = input.positionCS.xy - 0.5f;
            // 標本の位置の揺らぎ(縞を消す)。
            float jitter = InterleavedGradientNoise(input.positionCS.xy, 0);
            [loop]
            for (int i = 0; i < count; i++)
            {
                float t = (i + jitter) / count;
                // 周囲で最大の動きの線。向きの違う物(手前を横切る物、逆へ流れる背景)を拾うので、両側を交互に見る。
                Accumulate(origin, neighbor * ((i & 1) != 0 ? -t : t), limit, velocityX, speedX, depthX, soft, revealed, sum, weight);
                // 自分の動きの線。同じ物の中の流れは、自分の動きの先の側から来る。
                if (speedX >= 0.5f)
                    Accumulate(origin, velocityX * t, limit, velocityX, speedX, depthX, soft, revealed, sum, weight);
            }
            return float4(sum / weight, center.a);
        }
        ENDHLSL

        Pass
        {
            Name "Tile Max"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment TileMax
            ENDHLSL
        }
        Pass
        {
            Name "Neighbor Max"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment NeighborMax
            ENDHLSL
        }
        Pass
        {
            Name "Reconstruct"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Reconstruct
            ENDHLSL
        }
    }
}
