---
id: technical.logical-numbers
status: draft
description: The range and step of Scalar (Q95.96, 192 bit) for positions and lengths and RotationScalar (Q1.126, 128 bit) for rotations, the policy of never silently rounding an overflow (APIs that start with Try), and a comparison with float32 and float64.
translationOf: f3d6cf9686fa57eb
---
# Logical numbers and precision

Omni's Logical coordinates are held as fixed-point numbers, not floating-point numbers. This page defines the form, range, step and rounding rules of `Scalar`, used for positions and lengths, and of `RotationScalar`, used for rotation components.

## Key points

- `Scalar` is a Q95.96 fixed-point number (192 bit, signed two's complement). Its range is about $\pm 3.96\times10^{28}$ m, and its step is $2^{-96} \approx 1.26\times10^{-29}$ m everywhere.
- `RotationScalar` is a Q1.126 fixed-point number (128 bit). It is used for quaternion components. Its range is $[-2,\,2 - 2^{-126}]$ and its step is $2^{-126}$.
- Every operation that can overflow is an API whose name starts with `Try`. When the range is exceeded it returns failure; it never silently wraps around or clamps to a limit.

## Symbols

| Symbol | Meaning |
| --- | --- |
| $x$ | The value of a `Scalar` (m) |
| $X$ | The raw integer of a `Scalar` (`Raw`; a 192-bit signed integer) |
| $q$ | The value of a `RotationScalar` |
| $Q$ | The raw integer of a `RotationScalar` (128 bit) |
| $\operatorname{rne}(\cdot)$ | Rounding to nearest even (exactly halfway goes to the even side) |

## Definition

### Scalar (Q95.96)

$$
x = \frac{X}{2^{96}}, \qquad -2^{191} \le X \le 2^{191} - 1
$$

$$
-2^{95} \le x \le 2^{95} - 2^{-96}, \qquad \Delta x = 2^{-96}
$$

| Item | Value | Public constant |
| --- | ---: | --- |
| Total number of bits | 192 (64 bit × 3) | `Precision.TotalBits`, `Precision.LimbCount` |
| Number of fractional bits | 96 | `Precision.FractionalBits`, `Scalar.FractionalBits` |
| Number of integer bits (excluding the sign) | 95 | `Precision.IntegerBits` |
| Maximum value | $2^{95} - 2^{-96} \approx 3.96\times10^{28}$ m | `Scalar.MaxValue` |
| Minimum value | $-2^{95}$ m | `Scalar.MinValue` |
| Step (smallest positive value) | $2^{-96} \approx 1.26\times10^{-29}$ m | `Precision.CurrentResolution` |

The form is fixed at Q95.96. It never changes at run time or through settings.

![The 192-bit Scalar has 1 sign bit, 95 integer bits and 96 fractional bits, split into three 64-bit parts. The 128-bit RotationScalar has 1 sign bit, 1 integer bit and 126 fractional bits.](../../Shared/Diagrams/fixed-point-layout.svg)

### RotationScalar (Q1.126)

$$
q = \frac{Q}{2^{126}}, \qquad -2 \le q \le 2 - 2^{-126}, \qquad \Delta q = 2^{-126} \approx 1.18\times10^{-38}
$$

A quaternion component always lies in $[-1, 1]$, so one integer bit is enough (`Precision.RotationFractionalBits` = 126). The product with a position is computed after widening the rotation value to 192 bit.

## Rules for operations

### Returning failure

A result outside the range returns failure (`false`) and sets the result to 0.

| Operation | Public API | Rounding | Fails when |
| --- | --- | --- | --- |
| Addition, subtraction, sign inversion | `Scalar.TryAdd`, `Scalar.TrySubtract`, `Scalar.TryNegate` | No rounding (exact) | The result is outside the range; negating `MinValue` |
| Multiplication | `Scalar.TryMultiply` | The exact product is formed, then $\operatorname{rne}$ once | The result is outside the range |
| Division, reciprocal | `Scalar.TryDivide`, `Scalar.TryReciprocal` | The quotient gets $\operatorname{rne}$ once. Less than half a step becomes 0 | Division by 0; the result is outside the range |
| Multiplying by a power of two | `Scalar.TryScaleByPowerOfTwo` | A shift of the raw integer. If a remainder appears, $\operatorname{rne}$ | The result is outside the range |
| Square root | `Scalar.TrySqrt` | A fixed-length integer computation | 0 or a negative value (0 is also treated as failure) |
| Reciprocal square root | `Scalar.TryReciprocalSqrt` | Converged by iteration (Newton's method). The error is within $4\max(1, 1/\sqrt{x}) + 0.5\sqrt{x}$ steps | 0, a negative value, or exactly 1 step |
| Linear interpolation | `Scalar.TryLerp` | In the order $a + (b - a)\,t$ | $t \notin [0, 1]$; $b - a$ is outside the range |
| From `float` or `double` | `Scalar.TryFromFloat`, `Scalar.TryFromDouble` | $\operatorname{rne}$ | Not finite; outside the range |
| To `float` | `Scalar.TryToFloat` | $\operatorname{rne}$ | Outside the range of `float` |
| To `double` | `Scalar.TryToDouble` | $\operatorname{rne}$ | (Always succeeds for a value within the range) |

`Scalar.TryLerp` computes in the order $a + (b - a)\,t$ rather than $a\,(1-t) + b\,t$ in order to preserve the precision of the difference between huge endpoints (for example, endpoints at $10^{11}$ m whose difference is 1 m). When $t$ is 0 or 1, it returns the endpoint as it is.

### Rotation precision

Normalization and interpolation hold their coefficients as `Scalar` (steps of $2^{-96}$), so the error in the components of a unit quaternion that has gone through them is within about $4.75\times2^{-96}$ (about $6\times10^{-29}$), the upper limit stated in the implementation's comments. The error such a rotation causes in a position is on the order of distance × $10^{-28}$ or less.

## Comparison with floating-point numbers

The step of a floating-point number is proportional to the size of the value, while the step of a fixed-point number is constant. At distance $x$ from the origin, the difference from the neighboring value is as follows (within the range of normalized numbers).

$$
\Delta_{32}(x) = 2^{\lfloor \log_2 x \rfloor - 23}, \qquad \Delta_{64}(x) = 2^{\lfloor \log_2 x \rfloor - 52}, \qquad \Delta_{\text{Scalar}} = 2^{-96}
$$

### Numerical examples

Values computed with the formulas above.

| Distance from the origin | Landmark | float32 | float64 | Scalar |
| --- | --- | --- | ---: | --- |
| 1 m | | $1.19\times10^{-7}$ m | $2.22\times10^{-16}$ m | $1.26\times10^{-29}$ m |
| $10^{4}$ m | The standard safe zone | $9.77\times10^{-4}$ m | $1.82\times10^{-12}$ m | Same |
| $6.371\times10^{6}$ m | Radius of the Earth | 0.5 m | $9.31\times10^{-10}$ m | Same |
| $3.844\times10^{8}$ m | Earth to the Moon | 32 m | $5.96\times10^{-8}$ m | Same |
| $1.496\times10^{11}$ m | 1 astronomical unit | 16 384 m | $3.05\times10^{-5}$ m | Same |
| $9.461\times10^{15}$ m | 1 light year | $1.07\times10^{9}$ m | 2 m | Same |
| $4.4\times10^{26}$ m | Radius of the observable universe | $3.69\times10^{19}$ m | $6.87\times10^{10}$ m | Same |
| $2^{95}$ m | Upper limit of Scalar | $4.72\times10^{21}$ m | $8.80\times10^{12}$ m | Same |

The float32 step exceeds 1 mm from $2^{14} = 16\,384$ m. Omni's standard safe zone ($10^{4}$ m) is placed just short of this ([Coordinate spaces](coordinate-spaces.md#safe-zone)).

What is passed to the GPU is not absolute coordinates but the difference from the Camera, as a shared exponent and a float32 mantissa. The GPU step is therefore proportional not to the distance from the origin but to the distance $r$ from the Camera ($\approx r\cdot2^{-23}$).

### Try it

Move the distance from the origin and the distance from the Camera to compare the step of each representation.

<iframe class="omni-interactive" src="../../Shared/Interactive/float-precision/index.html" title="Compare the position step at each distance" loading="lazy" height="900"></iframe>

If the tool does not appear, [open it on its own](../../Shared/Interactive/float-precision/index.html).

## The form of the implementation

- The raw value of a `Scalar` is a 64-bit × 3 two's complement. Multiplication forms the exact product in a 384-bit intermediate value (`Precision.WideBits`) before rounding.
- Saved values are written as 64 bit × 3 for positions and lengths and 64 bit × 2 for rotations. The saved values of positions and lengths from earlier versions (64 bit × 2, Q95.32) are read as the same numbers.
- Conditions the caller must keep (for example, not passing `int.MinValue` to `Scalar.TryScaleByPowerOfTwo`) are checked only in the Editor and Development Builds where `UNITY_ASSERTIONS` is defined, and reported in the log. The checks do not change the return value. In release builds the checks are removed entirely.

## Limits

- The range is $\pm 2^{95}$ m. The radius of the observable universe (about $4.4\times10^{26}$ m) fits.
- Values finer than the step cannot be represented. A result of half of $2^{-96}$ m or less becomes 0.
- Logical operations are done on the CPU. The GPU handles only the difference from the Camera, as `float` ([Coordinate spaces](coordinate-spaces.md)).

## Sources

| Content | File | Functions and constants |
| --- | --- | --- |
| The fixed form and constants | `Assets/Omni/Core/Runtime/Logical/Precision.cs` | `TotalBits` (192), `FractionalBits` (96), `IntegerBits` (95), `RotationFractionalBits` (126), `LimbCount` (3), `WideBits` (384), `CurrentResolution` |
| Definition of the position value and the rules for operations | `Assets/Omni/Core/Runtime/Logical/Scalar.cs` | The type's comments, `MaxValue`, `MinValue`, `TryAdd`, `TryMultiply`, `TryDivide`, `TryScaleByPowerOfTwo`, `TryLerp`, `TryFromFloat`, `TryToFloat`, `TryToDouble` |
| Definition and precision of the rotation value | `Assets/Omni/Core/Runtime/Logical/RotationScalar.cs` | The type's comments |
| The form of saved values, the policy for checks | `DevelopmentDocs/OmniUniversalInvariants.md` | "Coordinates and conversion to finite values" |
| Remaining work for the move to 192 bit (speed measurements) | `DevelopmentDocs/Plans/0.1.0/Logical192.md` | "Remaining steps" |

## Related

- [Coordinate spaces](coordinate-spaces.md): the flow of taking the difference and passing it to the GPU
- [The radial logarithmic mapping](radial-mapping.md): the values of the mapping up to $2^{95}$ m
- [Scalar](../APIReference/CSharp/Runtime/logical/scalar.md), [RotationScalar](../APIReference/CSharp/Runtime/logical/rotation-scalar.md), [Precision](../APIReference/CSharp/Runtime/logical/precision.md): API reference
- [Logical Transform](../02_UserGuide/logical-transform.md): the component for entering positions
