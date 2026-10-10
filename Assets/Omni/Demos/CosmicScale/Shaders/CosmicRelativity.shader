// CosmicHierarchy の2周目（光速に近い旅）: 静止系で描いた画面（_CosmicRelativitySource）を、動くカメラから見た画面へ描き替えます（全画面の三角形）。
// CosmicLensPass が透明物体の後（ポストエフェクトの前、HDR の線形の色）に、2周目の区間だけ描きます。物体を描かないので Radial の契約は持ちません。
// 1. 画素の向き（観測者の系、縦の半画角の tan = _CosmicRelativityView.x）の光の進む向きを、カメラの系の速度 β でローレンツ変換して静止系へ（光行差）。
// 2. 静止系の向きを、静止系で描いた画面（対称、縦の半画角の tan = _CosmicRelativityView.y）へ投影して色を引きます。
// 3. ドップラー因子 D = 1 / (γ (1 − β·見る向き)) で色と明るさを変えます。画素の R・B から色温度 T を Wien 近似で推定し、チャンネルごとに
//    exp((hν/kT)(1 − 1/D)) を掛けます（黒体なら温度 D·T の黒体に一致）。輝度の倍率は 1/16〜16 に制限してから
//    0.2 乗に圧縮します（表示用。色の変わり方はそのまま。CosmicRelativity.MaxGain・BrightnessExponent）。
// 4. 前方の強い青方偏移は、輝度を保って色合いを紫へ寄せます（演出。黒体の色は物理では青白で止まる）。式は CosmicRelativity.cs と同じです。
Shader "Hidden/Omni/CosmicScale/CosmicRelativity"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Name "CosmicRelativity"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend Off

            HLSLPROGRAM
            #pragma vertex CosmicRelativityVertex
            #pragma fragment CosmicRelativityFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D_X(_CosmicRelativitySource); SAMPLER(sampler_CosmicRelativitySource);
            // xyz = カメラの系の速度 β（右・上・前、光速比）、w = 有効なら 1。
            float4 _CosmicRelativityBeta;
            // x = 観測者の画面の縦の半画角の tan、y = 静止系で描いた画面の縦の半画角の tan、z = 輝度の倍率の上限、w = 輝度の比の圧縮の指数。
            float4 _CosmicRelativityView;

            // チャンネルの代表波長（610・550・465 nm）の hν/k（K）。
            static const float3 CosmicChannelKelvin = float3(0.014388 / 610e-9, 0.014388 / 550e-9, 0.014388 / 465e-9);
            static const float3 CosmicLuminance = float3(0.2126, 0.7152, 0.0722);
            // 紫の演出（CosmicRelativity.VioletStart・VioletFull・VioletTint と同じ値）。
            static const float CosmicVioletStart = 1.1;
            static const float CosmicVioletFull = 2.0;
            static const float3 CosmicVioletTint = float3(0.75, 0.45, 1.0);

            struct CosmicRelativityVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            CosmicRelativityVaryings CosmicRelativityVertex(uint vertexID : SV_VertexID)
            {
                CosmicRelativityVaryings output;
                output.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                return output;
            }

            float3 CosmicDopplerShift(float3 color, float doppler)
            {
                float before = dot(color, CosmicLuminance);
                if (before <= 1e-10) return 0;
                float denominator = 3.0 * log(610.0 / 465.0) - log(max(color.b, 1e-8) / max(color.r, 1e-8));
                float kelvin = denominator > 1e-6 ? (CosmicChannelKelvin.z - CosmicChannelKelvin.x) / denominator : 40000.0;
                kelvin = clamp(kelvin, 1500.0, 40000.0);
                float3 gain = exp(CosmicChannelKelvin / kelvin * (1.0 - 1.0 / max(doppler, 1e-6)));
                float3 shifted = color * gain;
                float ratio = dot(shifted, CosmicLuminance) / before;
                float limit = _CosmicRelativityView.z;
                float limited = clamp(ratio, 1.0 / limit, limit);
                float3 result = shifted * (pow(limited, _CosmicRelativityView.w) / max(ratio, 1e-20));
                float violet = smoothstep(CosmicVioletStart, CosmicVioletFull, doppler);
                if (violet > 0.0)
                {
                    float3 tinted = result * lerp(1.0, CosmicVioletTint, violet);
                    float tintedLuminance = dot(tinted, CosmicLuminance);
                    if (tintedLuminance > 1e-20) result = tinted * (dot(result, CosmicLuminance) / tintedLuminance);
                }
                return result;
            }

            half4 CosmicRelativityFragment(CosmicRelativityVaryings input) : SV_Target
            {
                float2 pixel = input.positionCS.xy / _ScaledScreenParams.xy;
                // 画面の上下は CosmicPlungeShading.hlsl と同じ判定（投影が反転した描画先では、画素の行 0 が景色の下）。
#if UNITY_UV_STARTS_AT_TOP
                float flip = _ProjectionParams.x;
#else
                float flip = -_ProjectionParams.x;
#endif
                float2 ndc = float2(pixel.x * 2.0 - 1.0, (1.0 - pixel.y * 2.0) * flip);
                float aspect = _ScaledScreenParams.x / _ScaledScreenParams.y;
                float tanObserved = _CosmicRelativityView.x, tanRest = _CosmicRelativityView.y;
                float3 view = normalize(float3(ndc.x * tanObserved * aspect, ndc.y * tanObserved, 1.0));
                float3 beta = _CosmicRelativityBeta.xyz;
                float b2 = dot(beta, beta);
                float3 restView = view;
                float doppler = 1.0;
                if (b2 > 1e-10)
                {
                    float gamma = rsqrt(max(1.0 - b2, 1e-6));
                    float3 bhat = beta * rsqrt(b2);
                    float3 n = -view;
                    float3 nRest = (n + gamma * beta + (gamma - 1.0) * dot(n, bhat) * bhat) / (gamma * (1.0 + dot(beta, n)));
                    restView = -normalize(nRest);
                    doppler = 1.0 / (gamma * (1.0 - dot(beta, view)));
                }
                if (restView.z <= 1e-5) return half4(0, 0, 0, 1);
                float2 restNdc = float2(restView.x / restView.z / (tanRest * aspect), restView.y / restView.z / tanRest);
                if (any(abs(restNdc) > 1.0)) return half4(0, 0, 0, 1);
                float2 uv = float2(restNdc.x * 0.5 + 0.5, (1.0 - restNdc.y * flip) * 0.5);
                float3 color = SAMPLE_TEXTURE2D_X(_CosmicRelativitySource, sampler_CosmicRelativitySource, uv).rgb;
                return half4(CosmicDopplerShift(color, doppler), 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
