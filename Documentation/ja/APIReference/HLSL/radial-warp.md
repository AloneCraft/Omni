---
id: "api.page.HLSL.radial-warp"
generated: true
---
# 写像の関数(RadialWarp.hlsl)

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/page.HLSL.radial-warp.md に書く。 -->

ソース: `Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl`

## RadialMapLog2ScaledDistance

```hlsl
float RadialMapLog2ScaledDistance(float log2ScaledDistance, float S, float mode, float reserved)
```

(説明はまだありません)

## RadialUnmapLog2Distance

```hlsl
float RadialUnmapLog2Distance(float mappedDistance, float S, float mode, float reserved, float log2ViewScale)
```

(説明はまだありません)

## RadialUnmapDistance

```hlsl
float RadialUnmapDistance(float mappedDistance, float S, float mode, float reserved, float log2ViewScale)
```

(説明はまだありません)

## RadialMapRelativeExponent

```hlsl
float3 RadialMapRelativeExponent(float3 relativeMantissa, float relativeExponent, float S, float mode, float reserved, float log2ViewScale)
```

(説明はまだありません)

## RadialUnmapRelativeExponent

```hlsl
void RadialUnmapRelativeExponent(float3 mappedRelative, float S, float mode, float reserved, float log2ViewScale, out float3 relativeMantissa, out float relativeExponent)
```

(説明はまだありません)

## RadialUnmapRelative

```hlsl
float3 RadialUnmapRelative(float3 mappedRelative, float S, float mode, float reserved, float log2ViewScale)
```

(説明はまだありません)

## RadialSampleRelativeExponent

```hlsl
RadialMapSample RadialSampleRelativeExponent(float3 relativeMantissa, float relativeExponent, float S, float mode, float reserved, float log2ViewScale)
```

(説明はまだありません)

## RadialAddExponentVectors

```hlsl
void RadialAddExponentVectors(float3 leftMantissa, float leftExponent, float3 rightMantissa, float rightExponent, out float3 resultMantissa, out float resultExponent)
```

(説明はまだありません)

## RadialApplyJacobianForward

```hlsl
float3 RadialApplyJacobianForward(float3 logicalDirection, RadialMapSample sample)
```

(説明はまだありません)

## RadialApplyJacobianInverseTranspose

```hlsl
float3 RadialApplyJacobianInverseTranspose(float3 logicalNormal, RadialMapSample sample)
```

(説明はまだありません)

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
