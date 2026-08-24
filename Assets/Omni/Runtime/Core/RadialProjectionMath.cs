using System;
using Unity.Mathematics;

namespace Omni.Core
{
    /// <summary>
    /// Provides allocation-free projection functions for converting ScaleSpace logical values.
    /// </summary>
    public static class ScaleProjectionMath
    {
        private const double NaturalLogOfTwo = 0.69314718055994530942;
        private const double InverseNaturalLogOfTwo = 1.4426950408889634074;
        private const double SeriesThreshold = 1.0e-4;
        private const int SeriesTermCount = 12;

        private static readonly double LogDoubleMaximum = Math.Log(double.MaxValue);
        private static readonly double LogDoubleMinimum = Math.Log(double.Epsilon);

        /// <summary>
        /// Tries to transform a logical world position into camera-relative space.
        /// </summary>
        /// <remarks>
        /// Position subtraction and quaternion-vector multiplication are both performed in double precision.
        /// The supplied quaternion is normalized before its inverse is applied.
        /// </remarks>
        /// <param name="objectLogicalPosition">The object's logical world position.</param>
        /// <param name="cameraLogicalPosition">The camera's logical world position.</param>
        /// <param name="cameraLogicalRotation">The camera's logical world rotation.</param>
        /// <param name="cameraSpace">The camera-relative position, or zero on failure.</param>
        /// <returns><see langword="true"/> when every input and output is finite and the rotation is valid.</returns>
        public static bool TryToCameraSpace(
            double3 objectLogicalPosition,
            double3 cameraLogicalPosition,
            quaternion cameraLogicalRotation,
            out double3 cameraSpace)
        {
            cameraSpace = double3.zero;
            if (!IsFinite(objectLogicalPosition) ||
                !IsFinite(cameraLogicalPosition) ||
                !TryGetInverseNormalizedQuaternion(cameraLogicalRotation, out double4 inverseRotation))
            {
                return false;
            }

            double3 relative = objectLogicalPosition - cameraLogicalPosition;
            if (!IsFinite(relative))
            {
                return false;
            }

            double maximumComponent = MaxAbs(relative);
            if (maximumComponent == 0.0)
            {
                return true;
            }

            double3 scaledRelative = relative / maximumComponent;
            double3 rotatedScaled = RotateByNormalizedQuaternion(scaledRelative, inverseRotation);
            double3 candidate = rotatedScaled * maximumComponent;
            if (!IsFinite(candidate))
            {
                return false;
            }

            cameraSpace = candidate;
            return true;
        }

        /// <summary>
        /// Tries to apply an isotropic radial logarithmic mapping.
        /// </summary>
        /// <param name="relativePosition">The position relative to the projection origin.</param>
        /// <param name="radialScale">The positive finite radial scale S.</param>
        /// <param name="mappedPosition">The mapped position, or zero on failure.</param>
        /// <returns><see langword="true"/> when all inputs and outputs are finite.</returns>
        public static bool TryMapRadialLogarithmic(
            double3 relativePosition,
            double radialScale,
            out double3 mappedPosition)
        {
            mappedPosition = double3.zero;
            if (!IsFinite(relativePosition) || !IsFinite(radialScale) || radialScale <= 0.0)
            {
                return false;
            }

            if (!TryGetScaledMagnitude(
                    relativePosition,
                    out double maximumComponent,
                    out double scaledMagnitude))
            {
                return false;
            }

            if (maximumComponent == 0.0)
            {
                return true;
            }

            double3 direction = (relativePosition / maximumComponent) / scaledMagnitude;
            double mappedDistance;

            if (maximumComponent <= radialScale / scaledMagnitude)
            {
                double magnitude = maximumComponent * scaledMagnitude;
                double ratio = magnitude / radialScale;

                mappedDistance = ratio == 0.0
                    ? magnitude * InverseNaturalLogOfTwo
                    : radialScale * (LogOnePlus(ratio) * InverseNaturalLogOfTwo);
            }
            else
            {
                double logRatio =
                    Math.Log(maximumComponent) -
                    Math.Log(radialScale) +
                    Math.Log(scaledMagnitude);
                double logOnePlusRatio = logRatio + LogOnePlus(Math.Exp(-logRatio));
                mappedDistance = radialScale * (logOnePlusRatio * InverseNaturalLogOfTwo);
            }

            double3 candidate = direction * mappedDistance;
            if (!IsFinite(mappedDistance) || mappedDistance <= 0.0 || !IsFinite(candidate))
            {
                return false;
            }

            mappedPosition = candidate;
            return true;
        }

        /// <summary>
        /// Tries to reverse an isotropic radial logarithmic mapping.
        /// </summary>
        /// <param name="mappedPosition">The mapped position relative to the projection origin.</param>
        /// <param name="radialScale">The positive finite radial scale S used for the forward mapping.</param>
        /// <param name="relativePosition">The reconstructed relative position, or zero on failure.</param>
        /// <returns><see langword="true"/> when all inputs and outputs are finite.</returns>
        public static bool TryUnmapRadialLogarithmic(
            double3 mappedPosition,
            double radialScale,
            out double3 relativePosition)
        {
            relativePosition = double3.zero;
            if (!IsFinite(mappedPosition) || !IsFinite(radialScale) || radialScale <= 0.0)
            {
                return false;
            }

            if (!TryGetScaledMagnitude(
                    mappedPosition,
                    out double maximumComponent,
                    out double scaledMagnitude))
            {
                return false;
            }

            if (maximumComponent == 0.0)
            {
                return true;
            }

            if (maximumComponent > double.MaxValue / scaledMagnitude)
            {
                return false;
            }

            double mappedDistance = maximumComponent * scaledMagnitude;
            double ratio = mappedDistance / radialScale;
            double radialDistance;

            if (ratio == 0.0)
            {
                radialDistance = mappedDistance * NaturalLogOfTwo;
            }
            else
            {
                double exponent = ratio * NaturalLogOfTwo;
                if (!IsFinite(exponent))
                {
                    return false;
                }

                if (exponent <= 0.5)
                {
                    radialDistance = radialScale * ExponentialMinusOne(exponent);
                }
                else
                {
                    double logExponentialMinusOne =
                        exponent + LogOnePlus(-Math.Exp(-exponent));
                    double logRadialDistance =
                        Math.Log(radialScale) + logExponentialMinusOne;

                    if (!IsFinite(logRadialDistance) ||
                        logRadialDistance > LogDoubleMaximum ||
                        logRadialDistance < LogDoubleMinimum)
                    {
                        return false;
                    }

                    radialDistance = Math.Exp(logRadialDistance);
                }
            }

            if (!IsFinite(radialDistance) || radialDistance <= 0.0)
            {
                return false;
            }

            double3 direction = (mappedPosition / maximumComponent) / scaledMagnitude;
            double3 candidate = direction * radialDistance;
            if (!IsFinite(candidate))
            {
                return false;
            }

            relativePosition = candidate;
            return true;
        }

        /// <summary>
        /// Tries to apply the HybridLinearLog mapping: linear for d &lt;= R, logarithmic beyond R.
        /// For d &lt;= R, MapDistance = d. For d &gt; R, MapDistance = R + O * log2(d / R).
        /// This is position-continuous at d = R but not derivative-continuous. Whether to add a
        /// Transition Band around the boundary to smooth the derivative is an open design
        /// question, not decided here.
        /// <para>
        /// View Scale (M) is intentionally not a parameter here: it is applied by the caller
        /// (<see cref="Omni.RadialSettings"/>) as a uniform multiplier on the
        /// result of this function (M-outside), never on <paramref name="relativePosition"/>
        /// beforehand. Folding M into the input here would shift the logical distance at which
        /// the linear region transitions to the logarithmic one whenever M changes, which is
        /// exactly the invariant View Scale must preserve.
        /// </para>
        /// </summary>
        /// <param name="relativePosition">The position relative to the projection origin.</param>
        /// <param name="linearRadiusUnity">The positive finite linear/log boundary (R).</param>
        /// <param name="octaveUnits">The positive finite logarithmic compression rate (O).</param>
        /// <param name="mappedPosition">The mapped position, or zero on failure.</param>
        /// <returns><see langword="true"/> when all inputs and outputs are finite.</returns>
        public static bool TryMapHybridLinearLog(
            double3 relativePosition,
            double linearRadiusUnity,
            double octaveUnits,
            out double3 mappedPosition)
        {
            mappedPosition = double3.zero;
            if (!IsFinite(relativePosition) ||
                !IsFinite(linearRadiusUnity) || linearRadiusUnity <= 0.0 ||
                !IsFinite(octaveUnits) || octaveUnits <= 0.0)
            {
                return false;
            }

            if (!TryGetScaledMagnitude(relativePosition, out double maximumComponent, out double scaledMagnitude))
            {
                return false;
            }

            if (maximumComponent == 0.0)
            {
                return true;
            }

            double3 direction = (relativePosition / maximumComponent) / scaledMagnitude;

            // d = maximumComponent * scaledMagnitude, compared/logged in log-space so an
            // extreme maximumComponent (near double.MaxValue) never overflows the product itself.
            double logD = Math.Log(maximumComponent) + Math.Log(scaledMagnitude);
            if (!IsFinite(logD))
            {
                return false;
            }

            double mappedDistance;
            if (logD <= Math.Log(linearRadiusUnity))
            {
                double d = maximumComponent * scaledMagnitude;
                if (!IsFinite(d) || d < 0.0)
                {
                    return false;
                }

                mappedDistance = d;
            }
            else
            {
                double logRatio = (logD - Math.Log(linearRadiusUnity)) * InverseNaturalLogOfTwo;
                double logTerm = octaveUnits * logRatio;
                if (!IsFinite(logTerm))
                {
                    return false;
                }

                mappedDistance = linearRadiusUnity + logTerm;
            }

            if (!IsFinite(mappedDistance) || mappedDistance < 0.0)
            {
                return false;
            }

            double3 candidate = direction * mappedDistance;
            if (!IsFinite(candidate))
            {
                return false;
            }

            mappedPosition = candidate;
            return true;
        }

        /// <summary>
        /// Tries to reverse the HybridLinearLog mapping applied by
        /// <see cref="TryMapHybridLinearLog"/>. View Scale (M) is not a parameter here for the
        /// same reason it is not a parameter of the forward mapping; see that method's remarks.
        /// </summary>
        /// <param name="mappedPosition">The mapped position relative to the projection origin.</param>
        /// <param name="linearRadiusUnity">The positive finite linear/log boundary (R) used for the forward mapping.</param>
        /// <param name="octaveUnits">The positive finite logarithmic compression rate (O) used for the forward mapping.</param>
        /// <param name="relativePosition">The reconstructed relative position, or zero on failure.</param>
        /// <returns><see langword="true"/> when all inputs and outputs are finite.</returns>
        public static bool TryUnmapHybridLinearLog(
            double3 mappedPosition,
            double linearRadiusUnity,
            double octaveUnits,
            out double3 relativePosition)
        {
            relativePosition = double3.zero;
            if (!IsFinite(mappedPosition) ||
                !IsFinite(linearRadiusUnity) || linearRadiusUnity <= 0.0 ||
                !IsFinite(octaveUnits) || octaveUnits <= 0.0)
            {
                return false;
            }

            if (!TryGetScaledMagnitude(mappedPosition, out double maximumComponent, out double scaledMagnitude))
            {
                return false;
            }

            if (maximumComponent == 0.0)
            {
                return true;
            }

            double3 direction = (mappedPosition / maximumComponent) / scaledMagnitude;
            double mappedDistance = maximumComponent * scaledMagnitude;

            double x;
            if (mappedDistance <= linearRadiusUnity)
            {
                x = mappedDistance;
            }
            else
            {
                double exponent = (mappedDistance - linearRadiusUnity) / octaveUnits;
                double ratio = Math.Pow(2.0, exponent);
                if (!IsFinite(ratio))
                {
                    return false;
                }

                x = linearRadiusUnity * ratio;
            }

            if (!IsFinite(x) || x < 0.0)
            {
                return false;
            }

            double3 candidate = direction * x;
            if (!IsFinite(candidate))
            {
                return false;
            }

            relativePosition = candidate;
            return true;
        }

        private static bool TryGetInverseNormalizedQuaternion(
            quaternion value,
            out double4 inverseNormalized)
        {
            inverseNormalized = double4.zero;
            float4 components = value.value;
            if (!IsFinite(components.x) ||
                !IsFinite(components.y) ||
                !IsFinite(components.z) ||
                !IsFinite(components.w))
            {
                return false;
            }

            double x = components.x;
            double y = components.y;
            double z = components.z;
            double w = components.w;
            double lengthSquared = (x * x) + (y * y) + (z * z) + (w * w);
            if (!IsFinite(lengthSquared) || lengthSquared <= 0.0)
            {
                return false;
            }

            double inverseLength = 1.0 / Math.Sqrt(lengthSquared);
            inverseNormalized = new double4(
                -x * inverseLength,
                -y * inverseLength,
                -z * inverseLength,
                w * inverseLength);
            return IsFinite(inverseNormalized);
        }

        private static double3 RotateByNormalizedQuaternion(double3 value, double4 rotation)
        {
            double x = rotation.x;
            double y = rotation.y;
            double z = rotation.z;
            double w = rotation.w;

            double m00 = 1.0 - (2.0 * ((y * y) + (z * z)));
            double m01 = 2.0 * ((x * y) - (z * w));
            double m02 = 2.0 * ((x * z) + (y * w));
            double m10 = 2.0 * ((x * y) + (z * w));
            double m11 = 1.0 - (2.0 * ((x * x) + (z * z)));
            double m12 = 2.0 * ((y * z) - (x * w));
            double m20 = 2.0 * ((x * z) - (y * w));
            double m21 = 2.0 * ((y * z) + (x * w));
            double m22 = 1.0 - (2.0 * ((x * x) + (y * y)));

            return new double3(
                (m00 * value.x) + (m01 * value.y) + (m02 * value.z),
                (m10 * value.x) + (m11 * value.y) + (m12 * value.z),
                (m20 * value.x) + (m21 * value.y) + (m22 * value.z));
        }

        private static bool TryGetScaledMagnitude(
            double3 value,
            out double maximumComponent,
            out double scaledMagnitude)
        {
            maximumComponent = 0.0;
            scaledMagnitude = 0.0;
            if (!IsFinite(value))
            {
                return false;
            }

            maximumComponent = MaxAbs(value);
            if (maximumComponent == 0.0)
            {
                return true;
            }

            double3 scaled = value / maximumComponent;
            scaledMagnitude = Math.Sqrt(
                (scaled.x * scaled.x) +
                (scaled.y * scaled.y) +
                (scaled.z * scaled.z));
            return IsFinite(scaledMagnitude) && scaledMagnitude > 0.0;
        }

        private static double LogOnePlus(double value)
        {
            if (Math.Abs(value) > SeriesThreshold)
            {
                return Math.Log(1.0 + value);
            }

            double result = 0.0;
            double power = value;
            for (int term = 1; term <= SeriesTermCount; term++)
            {
                double signedTerm = power / term;
                result += (term & 1) == 1 ? signedTerm : -signedTerm;
                power *= value;
            }

            return result;
        }

        private static double ExponentialMinusOne(double value)
        {
            if (Math.Abs(value) > SeriesThreshold)
            {
                return Math.Exp(value) - 1.0;
            }

            double result = 0.0;
            double term = 1.0;
            for (int index = 1; index <= SeriesTermCount; index++)
            {
                term *= value / index;
                result += term;
            }

            return result;
        }

        private static double MaxAbs(double3 value)
        {
            return Math.Max(
                Math.Abs(value.x),
                Math.Max(Math.Abs(value.y), Math.Abs(value.z)));
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(double3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(double4 value)
        {
            return
                IsFinite(value.x) &&
                IsFinite(value.y) &&
                IsFinite(value.z) &&
                IsFinite(value.w);
        }
    }
}
