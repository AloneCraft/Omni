// 夜の通りの段 0 の箱（AsteriaStructurePass.hlsl の Tag = −2）が使う、トリムシートの帯 1 本ぶんの平均。
// トリムシートは正方形で、縦に 8 本の帯（建物の外装の様式。kit.json の sheet）が並ぶ。帯の高さは「画像の高さ / 8」画素。
// 画像の大きさは取り込みの設定で変わる（マスター 4096、ティア web 1024・1gb 2048。AsteriaKitTierScope と取り込みの最大サイズ）ので、
// 「1 行 = 1 帯」になる mip の段（LOD）は画像の実寸から求める: LOD = log2(高さ / 8)（4096 で 9、2048 で 8、1024 で 7）。その mip は 8 × 8 画素で、帯の中央の行の 8 画素 = 帯の平均になる。
// LOD を固定（9）にすると、4096 の画像でしか帯の平均にならない: 1024 では 2 × 2 画素（1 行 = 4 帯）になり、双線形補間で隣の帯が混ざる。
// 検証用の compute（Tests/EditMode/Asteria/AsteriaTrimBandContract.compute）が同じ関数を呼ぶ（AsteriaTrimBandTests）。
#ifndef ASTERIA_STREET_TRIM_BAND_INCLUDED
#define ASTERIA_STREET_TRIM_BAND_INCLUDED

// トリムシートの帯の数。
static const float AsteriaTrimBandCount = 8.0;
// 各画素の rgb を切り詰めない（上限なし）。
static const float AsteriaTrimBandNoCap = 1.0e30;

// 1 行 = 1 帯になる mip の段。textureHeight は mip 0 の高さ（画素）。
float AsteriaTrimBandLod(float textureHeight)
{
    return max(0.0, log2(textureHeight / AsteriaTrimBandCount));
}

// 帯 band（0 〜 7。整数）のシート 1 周ぶんの平均。8 回の取り出し（横に 8 等分した位置。それぞれが mip の 1 画素）の rgb を rgbCap で切り詰めてから平均する
// （反射率の上限。上限が要らない画像は AsteriaTrimBandNoCap）。
float4 AsteriaTrimBandAverage(TEXTURE2D_PARAM(tex, samp), float band, float rgbCap)
{
    float width, height;
    tex.GetDimensions(width, height);
    float lod = AsteriaTrimBandLod(height);
    float bandV = (band + 0.5) / AsteriaTrimBandCount;
    float4 sum = 0.0;
    [unroll]
    for (int tap = 0; tap < 8; tap++)
    {
        float2 tapUv = float2((tap + 0.5) / 8.0, bandV);
        float4 texel = SAMPLE_TEXTURE2D_LOD(tex, samp, tapUv, lod);
        texel.rgb = min(texel.rgb, rgbCap);
        sum += texel * 0.125;
    }
    return sum;
}

#endif
