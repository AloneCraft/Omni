// Omni Radial 写像の数式だけを置く唯一の真実源です。
//
// このファイルは絶対 world 座標・CameraPos・Unity の view 行列を一切扱いません。
// 入力と出力は常に「Logical warp 中心からの相対ベクトル」です。呼び出し側は
//   Logical mantissa/exponent -> RadialMapRelativeExponent
//   objectMapped - eyeMapped -> rotation-only view -> projection
// の順序を守ってください。mapped 値へ巨大なカメラ平行移動を足してはいけません。
//
// 写像は Smooth Log ひとつだけです: F(d) = S·log2(1 + d·M/S)、S = 1（C# の RadialSettings.RadialScale）。
// 線形域（旧 ThresholdLinearLog）や曲線・S の選択はありません。近くが恒等になる構成では写像の扱いの誤りが
// 近景で見えず、描画の不具合を見つけられないためです（2026-10-04 の判断）。各関数の引数 S・reserved（旧線形半径）は
// 呼び出し側（生成されたシェーダーを含む）の形を保つために残しているだけで、読みません。mode は
// 写像する（OMNI_RADIAL_MODE_SMOOTHLOG）か、しない（OMNI_RADIAL_MODE_IDENTITY）かだけを表します。
#ifndef OMNI_RADIAL_WARP_INCLUDED
#define OMNI_RADIAL_WARP_INCLUDED

// Test-only globals. View-space X/Y and W continue to come from the actual URP projection.
// x enables split projection, y enables physical Graph raster, zw hold GPU projection row Z.
float4 _RadialGlobal_SplitProjection;
bool OmniRadialSplitProjectionEnabled() { return _RadialGlobal_SplitProjection.x > 0.5f; }
float4 OmniRadialMappedProjectionDepthRow() { return float4(0, 0, _RadialGlobal_SplitProjection.zw); }

float4x4 OmniRadialRasterProjection(float4x4 physical)
{
    if (OmniRadialSplitProjectionEnabled())
        physical[2] = OmniRadialMappedProjectionDepthRow();
    return physical;
}



// C#: RadialGlobalRenderSystem の SmoothLogModeValue・IdentityModeValue と一致させること。
#define OMNI_RADIAL_MODE_SMOOTHLOG          0.0

// RadialGlobalRenderSystem が写像しない描画（ワープ無効・RadialCamera 無し・正投影）にだけ配る内部センチネルです。
#define OMNI_RADIAL_MODE_IDENTITY          -1.0

// View Scale M は曲線の入力側に入り、q = logicalDistance * M を写像します。
// M 自体は巨大になり得るため、GPU へは log2(M) だけを渡します。
float RadialLog2OnePlusPowerOfTwo(float x)
{
    return max(x, 0.0f) + log2(1.0f + exp2(-abs(x)));
}

float RadialExp2Finite(float log2Value)
{
    return exp2(clamp(log2Value, -126.0f, 126.0f));
}

// q = 2^log2ScaledDistance を描画距離 F = log2(1 + q) へ写します（S = 1）。S・mode・reserved は読みません。
float RadialMapLog2ScaledDistance(
    float log2ScaledDistance,
    float S,
    float mode,
    float reserved)
{
    return RadialLog2OnePlusPowerOfTwo(log2ScaledDistance);
}

// RadialMapLog2ScaledDistance の逆関数です。戻り値は Logical 距離 d の log2 で、
// q=d*M の View Scale を入力側から取り除きます。巨大距離を一度 float 値へ
// 展開せず、後段が mantissa/exponent のまま扱えることを優先します。
float RadialUnmapLog2Distance(
    float mappedDistance,
    float S,
    float mode,
    float reserved,
    float log2ViewScale)
{
    if (mappedDistance <= 0.0f)
    {
        return -126.0f;
    }

    if (mode < -0.5f)
    {
        return log2(mappedDistance);
    }

    // mapped = log2(1+q)（S = 1）。x が大きい場合も exp2(x) を直接作らず、
    // log2(2^x-1) = x + log2(1-2^-x) として有限に保ちます。
    float x = mappedDistance;
    float log2Exp2MinusOne = x > 24.0f
        ? x
        : log2(max(exp2(x) - 1.0f, exp2(-126.0f)));
    return log2Exp2MinusOne - log2ViewScale;
}

float RadialUnmapDistance(
    float mappedDistance,
    float S,
    float mode,
    float reserved,
    float log2ViewScale)
{
    return RadialExp2Finite(RadialUnmapLog2Distance(
        mappedDistance, S, mode, reserved, log2ViewScale));
}

// mapped 中心相対ベクトルを Logical mantissa/exponent へ戻します。
// Decal の scene-depth 復元では、この指数表現を保ったまま world-origin 相対値を
// 差し引くことで、不要な巨大絶対 float の生成を避けます。
void RadialUnmapRelativeExponent(
    float3 mappedRelative,
    float S,
    float mode,
    float reserved,
    float log2ViewScale,
    out float3 relativeMantissa,
    out float relativeExponent)
{
    relativeMantissa = float3(0.0f, 0.0f, 0.0f);
    relativeExponent = 0.0f;
    float mappedDistance = length(mappedRelative);
    if (mappedDistance <= 0.0f)
    {
        return;
    }

    float log2Distance = RadialUnmapLog2Distance(
        mappedDistance, S, mode, reserved, log2ViewScale);
    relativeExponent = floor(log2Distance);
    relativeMantissa =
        (mappedRelative / mappedDistance) * exp2(log2Distance - relativeExponent);
}

float3 RadialUnmapRelative(
    float3 mappedRelative,
    float S,
    float mode,
    float reserved,
    float log2ViewScale)
{
    float3 mantissa;
    float exponent;
    RadialUnmapRelativeExponent(
        mappedRelative, S, mode, reserved, log2ViewScale, mantissa, exponent);
    return mantissa * RadialExp2Finite(exponent);
}

// 2つの「mantissa * 2^exponent」ベクトルを、大きい指数へ揃えて加算します。
void RadialAddExponentVectors(
    float3 leftMantissa,
    float leftExponent,
    float3 rightMantissa,
    float rightExponent,
    out float3 resultMantissa,
    out float resultExponent)
{
    // Zero has no scale. Aligning a nonzero vector to the exponent of zero can underflow its length.
    resultExponent = all(leftMantissa == 0.0f) ? rightExponent :
        (all(rightMantissa == 0.0f) ? leftExponent : max(leftExponent, rightExponent));
    float leftShift = clamp(leftExponent - resultExponent, -126.0f, 0.0f);
    float rightShift = clamp(rightExponent - resultExponent, -126.0f, 0.0f);
    resultMantissa =
        leftMantissa * exp2(leftShift) +
        rightMantissa * exp2(rightShift);
}

// 放射写像 F(r)=direction*mappedDistance の局所微分です。
// Tangential/Radial は logical 相対空間から mapped 相対空間への倍率の log2 です。
struct RadialMapSample
{
    float3 mappedRelative;
    float3 direction;
    float log2Distance;
    float log2TangentialScale;
    float log2RadialScale;
};

RadialMapSample RadialSampleRelativeExponent(
    float3 relativeMantissa,
    float relativeExponent,
    float S,
    float mode,
    float reserved,
    float log2ViewScale)
{
    RadialMapSample sample;
    sample.mappedRelative = float3(0.0f, 0.0f, 0.0f);
    sample.direction = float3(0.0f, 0.0f, 0.0f);
    sample.log2Distance = -126.0f;
    sample.log2TangentialScale = 0.0f;
    sample.log2RadialScale = 0.0f;

    float mantissaDistance = length(relativeMantissa);
    if (mantissaDistance <= 0.0f)
    {
        return sample;
    }

    // 方向は normalize（= v * rsqrt(dot(v, v))）で求めます。v / length(v) の形は、GPU の最適化で深度Pass・色Passごとに
    // 別の命令列へ書き換わり、画素ごとの深度（SV_Depth）が数 ulp ずれて Depth Priming の ZTest Equal で色が落ちます（実測）。
    sample.direction = normalize(relativeMantissa);
    sample.log2Distance = log2(mantissaDistance) + relativeExponent;

    if (mode < -0.5f)
    {
        sample.mappedRelative =
            relativeMantissa * RadialExp2Finite(relativeExponent);
        return sample;
    }

    float log2ScaledDistance = sample.log2Distance + log2ViewScale;
    float mappedDistance = RadialMapLog2ScaledDistance(
        log2ScaledDistance, S, mode, reserved);
    sample.mappedRelative = sample.direction * mappedDistance;

    // F(d)/d。mappedDistance=0 の極端なunderflowでも有限の下限へ倒します。
    float log2MappedDistance = log2(max(mappedDistance, exp2(-126.0f)));
    sample.log2TangentialScale = log2MappedDistance - sample.log2Distance;

    // d/d(logical d) [log2(1 + logical d*M)]
    // = M / (ln(2) * (1 + logical d*M)).
    sample.log2RadialScale =
        log2ViewScale - log2(0.69314718055994530942f) -
        RadialLog2OnePlusPowerOfTwo(log2ScaledDistance);
    return sample;
}

// Logical relative mantissa/exponent を camera-relative mapped 空間へ写します。
// 絶対 world 座標を返してはいけません。
float3 RadialMapRelativeExponent(
    float3 relativeMantissa,
    float relativeExponent,
    float S,
    float mode,
    float reserved,
    float log2ViewScale)
{
    RadialMapSample sample = RadialSampleRelativeExponent(
        relativeMantissa,
        relativeExponent,
        S,
        mode,
        reserved,
        log2ViewScale);
    return sample.mappedRelative;
}

float RadialDifferentialScale(float log2Scale)
{
    // Jacobian とその逆転置の中間演算をfiniteに保つ防波堤です。
    return exp2(clamp(log2Scale, -100.0f, 100.0f));
}

// tangent を放射写像の Jacobian で前進変換します。
float3 RadialApplyJacobianForward(
    float3 logicalDirection,
    RadialMapSample sample)
{
    float directionLengthSquared = dot(sample.direction, sample.direction);
    if (directionLengthSquared <= 0.0f)
    {
        return logicalDirection;
    }

    float3 radial = sample.direction * dot(logicalDirection, sample.direction);
    float3 tangential = logicalDirection - radial;
    return tangential * RadialDifferentialScale(sample.log2TangentialScale) +
        radial * RadialDifferentialScale(sample.log2RadialScale);
}

// normal を放射写像の Jacobian inverse-transpose で変換します。
float3 RadialApplyJacobianInverseTranspose(
    float3 logicalNormal,
    RadialMapSample sample)
{
    float directionLengthSquared = dot(sample.direction, sample.direction);
    if (directionLengthSquared <= 0.0f)
    {
        return normalize(logicalNormal);
    }

    float3 radial = sample.direction * dot(logicalNormal, sample.direction);
    float3 tangential = logicalNormal - radial;
    float3 mappedNormal =
        tangential * RadialDifferentialScale(-sample.log2TangentialScale) +
        radial * RadialDifferentialScale(-sample.log2RadialScale);
    float mappedLengthSquared = dot(mappedNormal, mappedNormal);
    return mappedLengthSquared > 0.0f
        ? mappedNormal * rsqrt(mappedLengthSquared)
        : normalize(logicalNormal);
}

#endif // OMNI_RADIAL_WARP_INCLUDED
