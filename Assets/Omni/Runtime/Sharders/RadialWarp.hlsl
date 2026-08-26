// ScaleSpace Radial 写像の数式だけを置く唯一の真実源です。
//
// このファイルは絶対 world 座標・CameraPos・Unity の view 行列を一切扱いません。
// 入力と出力は常に「Logical warp 中心からの相対ベクトル」です。呼び出し側は
//   Logical mantissa/exponent -> RadialMapRelativeExponent
//   objectMapped - eyeMapped -> rotation-only view -> projection
// の順序を守ってください。mapped 値へ巨大なカメラ平行移動を足してはいけません。
#ifndef SCALESPACE_RADIAL_WARP_INCLUDED
#define SCALESPACE_RADIAL_WARP_INCLUDED

// C#: ScaleSpace.RadialMode と一致させること。
#define SCALESPACE_RADIAL_MODE_SMOOTHLINEARLOG    0.0
#define SCALESPACE_RADIAL_MODE_THRESHOLDLINEARLOG 2.0

// RadialGlobalRenderSystem が WarpEnabled=false のときだけ配る内部センチネルです。
// 列挙値には入れません。
#define SCALESPACE_RADIAL_MODE_IDENTITY          -1.0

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

// q = 2^log2ScaledDistance を、現在の M-inside 曲線で描画距離へ写します。
float RadialMapLog2ScaledDistance(
    float log2ScaledDistance,
    float S,
    float mode,
    float linearR)
{
    if (S <= 0.001f)
    {
        return RadialExp2Finite(log2ScaledDistance);
    }

    if (mode > 1.5f)
    {
        float R = max(linearR, 0.001f);
        float log2R = log2(R);
        if (log2ScaledDistance <= log2R)
        {
            return RadialExp2Finite(log2ScaledDistance);
        }

        return R + S * (log2ScaledDistance - log2R);
    }

    float safeS = max(S, 0.001f);
    float ratioLog2 = log2ScaledDistance - log2(safeS);
    float softplusLog2 = RadialLog2OnePlusPowerOfTwo(ratioLog2);
    return safeS * softplusLog2;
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
    resultExponent = max(leftExponent, rightExponent);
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
    float linearR,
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

    sample.direction = relativeMantissa / mantissaDistance;
    sample.log2Distance = log2(mantissaDistance) + relativeExponent;

    if (mode < -0.5f)
    {
        sample.mappedRelative =
            relativeMantissa * RadialExp2Finite(relativeExponent);
        return sample;
    }

    float log2ScaledDistance = sample.log2Distance + log2ViewScale;
    float mappedDistance = RadialMapLog2ScaledDistance(
        log2ScaledDistance, S, mode, linearR);
    sample.mappedRelative = sample.direction * mappedDistance;

    // F(d)/d。mappedDistance=0 の極端なunderflowでも有限の下限へ倒します。
    float log2MappedDistance = log2(max(mappedDistance, exp2(-126.0f)));
    sample.log2TangentialScale = log2MappedDistance - sample.log2Distance;

    if (S <= 0.001f)
    {
        sample.log2RadialScale = log2ViewScale;
        return sample;
    }

    if (mode > 1.5f)
    {
        float R = max(linearR, 0.001f);
        if (log2ScaledDistance <= log2(R))
        {
            sample.log2RadialScale = log2ViewScale;
        }
        else
        {
            // d/d(logical d) [R + S log2(logical d * M / R)]
            // = S / (logical d * ln(2)).
            sample.log2RadialScale =
                log2(max(S, 0.001f)) - sample.log2Distance -
                log2(0.69314718055994530942f);
        }

        return sample;
    }

    // d/d(logical d) [S log2(1 + logical d*M/S)]
    // = M / (ln(2) * (1 + logical d*M/S)).
    float safeS = max(S, 0.001f);
    float ratioLog2 = log2ScaledDistance - log2(safeS);
    sample.log2RadialScale =
        log2ViewScale - log2(0.69314718055994530942f) -
        RadialLog2OnePlusPowerOfTwo(ratioLog2);
    return sample;
}

// Logical relative mantissa/exponent を camera-relative mapped 空間へ写します。
// 絶対 world 座標を返してはいけません。
float3 RadialMapRelativeExponent(
    float3 relativeMantissa,
    float relativeExponent,
    float S,
    float mode,
    float linearR,
    float log2ViewScale)
{
    RadialMapSample sample = RadialSampleRelativeExponent(
        relativeMantissa,
        relativeExponent,
        S,
        mode,
        linearR,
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

#endif // SCALESPACE_RADIAL_WARP_INCLUDED
