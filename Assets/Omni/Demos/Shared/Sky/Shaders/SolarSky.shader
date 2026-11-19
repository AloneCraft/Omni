// SolarSystem のスカイボックス（実在の恒星を、画面の 1 画素の大きさの点として描く。画像なし）。
// 星はエール輝星カタログ第5版（BSC5、肉眼で見える約 9,000 個）。方向は J2000 の黄道座標（ワールドの Y = 黄道北、X = 春分点）で、
// Editor の SolarSkyAuthoring が方向と明るさ・色を表へ焼きます。恒星は最も近くても約 27 万 AU 先なので、太陽系の中を動いても方向は変わらない（無限遠）。
// Radial の写像の外（無限遠の方向だけ）なので Radial 契約は持ちません。keyword は使いません。
//
// 表の引き方: 方向を立方体の面と格子の升目へ写し（SolarSkyCell）、その升目に入る星を 1 回の読み出しで得ます。
// 星の近くの升目（境界から _SolarSkyGrid.y ラジアン以内）にも同じ星を重ねて入れてあるので、隣の升目を読む必要はありません。
Shader "Omni/SolarSystem/SolarSky"
{
    Properties
    {
        _Exposure("Exposure", Float) = 1
        // R = 升目ごとの (開始位置 * 64 + 個数)。升目は幅 R、高さ 6R（面 0..5 を縦に並べる）。
        [NoScaleOffset] _SolarSkyCells("Cells", 2D) = "black" {}
        // 星 1 個が 2 画素: (方向 xyz, 見かけの等級) と (色 rgb, 0)。幅 _SolarSkyGrid.z。
        [NoScaleOffset] _SolarSkyStars("Stars", 2D) = "black" {}
        // x = 升目の分割数 R、y = 重ねる余白（ラジアン）、z = 星の表の幅。
        _SolarSkyGrid("Grid (R, margin rad, list width, -)", Vector) = (256, 0.005, 1024, 0)
        // ワールドの方向 → 表の方向(黄道座標)の回転(行ごと)。既定は回転なし(SolarSystem はワールドが黄道座標)。
        // ワールドの軸が違う Scene(EarthToMoon: +Y が天の北極)は、材質でこの 3 行を入れる。
        _SolarSkyRow0("World to sky row 0", Vector) = (1, 0, 0, 0)
        _SolarSkyRow1("World to sky row 1", Vector) = (0, 1, 0, 0)
        _SolarSkyRow2("World to sky row 2", Vector) = (0, 0, 1, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex SkyVertex
            #pragma fragment SkyFragment
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_SolarSkyCells);
            TEXTURE2D(_SolarSkyStars);

            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
                float4 _SolarSkyGrid;
                float4 _SolarSkyRow0;
                float4 _SolarSkyRow1;
                float4 _SolarSkyRow2;
            CBUFFER_END

            // 方向 → (升目の x, y, 面)。C# の SolarSkyAuthoring.Cell と同じ写像（面は主軸の符号、升目は atan で面内をほぼ等面積に割る）。
            int3 SolarSkyCell(float3 d, int resolution)
            {
                float3 a = abs(d);
                int face;
                float2 st;
                if (a.x >= a.y && a.x >= a.z) { face = d.x >= 0 ? 0 : 1; st = d.yz / a.x; }
                else if (a.y >= a.z) { face = d.y >= 0 ? 2 : 3; st = d.xz / a.y; }
                else { face = d.z >= 0 ? 4 : 5; st = d.xy / a.z; }
                float2 uv = atan(st) * (2.0 / PI) + 0.5;
                int2 cell = clamp((int2)floor(uv * resolution), 0, resolution - 1);
                return int3(cell, face);
            }

            float3 SolarSkyColor(float3 d, float pixelAngle)
            {
                int resolution = (int)(_SolarSkyGrid.x + 0.5);
                int3 cell = SolarSkyCell(d, resolution);
                float packed = LOAD_TEXTURE2D(_SolarSkyCells, int2(cell.x, cell.y + cell.z * resolution)).r;
                int code = (int)(packed + 0.5);
                int count = code & 63;
                int start = code >> 6;
                int width = (int)(_SolarSkyGrid.z + 0.5);
                // 星の広がりは余白の内に収める（余白の外の升目には星が入っていない）。
                float maxSigma = _SolarSkyGrid.y * 0.3;
                float3 sum = 0;
                for (int i = 0; i < count; i++)
                {
                    int texel = (start + i) * 2;
                    int2 at = int2(texel % width, texel / width);
                    float4 a = LOAD_TEXTURE2D(_SolarSkyStars, at);
                    float4 b = LOAD_TEXTURE2D(_SolarSkyStars, at + int2(1, 0));
                    float3 offset = d - a.xyz;
                    float distance2 = dot(offset, offset);
                    // 見かけの等級 m: 光の量は 10^(-0.4 m)。表示では差を縮め（べき 0.33）、明るい星ほど少し大きく描く。
                    float m = a.w;
                    float flux = pow(10.0, -0.4 * (m - 6.5));
                    float bright = saturate((6.6 - m) / 8.0);
                    float sigma = min(pixelAngle * (0.55 + 1.6 * bright * bright), maxSigma);
                    sigma = max(sigma, 1e-6);
                    float core = exp(-distance2 / (2.0 * sigma * sigma));
                    sum += b.rgb * (0.18 * pow(flux, 0.33) * core);
                }
                return sum;
            }

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };

            Varyings SkyVertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            half4 SkyFragment(Varyings input) : SV_Target
            {
                float3 world = normalize(input.direction);
                float3 d = float3(dot(_SolarSkyRow0.xyz, world), dot(_SolarSkyRow1.xyz, world), dot(_SolarSkyRow2.xyz, world));
                float3 dx = ddx(d), dy = ddy(d);
                float pixelAngle = max(sqrt(max(dot(dx, dx), dot(dy, dy))), 1e-6);
                return half4(SolarSkyColor(d, pixelAngle) * _Exposure, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
