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
        /// Tries to calculate the render-space unit size for a Scale Level.
        /// </summary>
        /// <param name="scaleLevel">The base-two exponent used by the linear projection.</param>
        /// <param name="unitSize">The resulting positive finite unit size, or zero on failure.</param>
        /// <returns><see langword="true"/> when the result is representable as a positive finite double.</returns>
        public static bool TryGetUnitSize(double scaleLevel, out double unitSize)
        {
            unitSize = 0.0;
            if (!IsFinite(scaleLevel) || scaleLevel < -1074.0)
            {
                return false;
            }

            double candidate = Math.Pow(2.0, scaleLevel);
            if (!IsFinite(candidate) || candidate <= 0.0)
            {
                return false;
            }

            unitSize = candidate;
            return true;
        }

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
        /// Tries to transform a logical world position into camera-relative space using Scale fixed-point
        /// arithmetic throughout (position subtraction + quaternion rotation), narrowing to
        /// double3 only at the very end. This is the Phase 4 high-precision counterpart to
        /// <see cref="TryToCameraSpace"/>: when the object and camera logical positions are both
        /// extremely large (beyond what double's ~15-17 significant digits can subtract
        /// accurately), this preserves precision through the subtraction and rotation steps that
        /// the double-based overload cannot. The rotation convention matches
        /// <see cref="TryToCameraSpace"/> exactly: cameraSpace = inverse(cameraRotation) rotate
        /// (objectPosition - cameraPosition).
        /// </summary>
        /// <param name="objectLogicalPosition">The object's logical world position.</param>
        /// <param name="cameraLogicalPosition">The camera's logical world position.</param>
        /// <param name="cameraLogicalRotation">The camera's logical world rotation; must already be a valid unit LogicalQuaternion.</param>
        /// <param name="cameraSpace">The camera-relative position, narrowed to double3, or zero on failure.</param>
        /// <returns><see langword="true"/> when every input and output is finite/representable.</returns>
        public static bool TryToCameraSpaceExact(
            in LogicalPosition3 objectLogicalPosition,
            in LogicalPosition3 cameraLogicalPosition,
            in LogicalQuaternion cameraLogicalRotation,
            out double3 cameraSpace)
        {
            cameraSpace = double3.zero;

            if (!LogicalVector3.TrySubtract(
                    objectLogicalPosition.Value, cameraLogicalPosition.Value, out LogicalVector3 relative))
            {
                return false;
            }

            if (!LogicalQuaternion.TryConjugate(cameraLogicalRotation, out LogicalQuaternion inverseCameraRotation))
            {
                return false;
            }

            if (!LogicalQuaternion.TryRotate(inverseCameraRotation, relative, out LogicalVector3 rotated))
            {
                return false;
            }

            var candidate = new double3(rotated.X.ToDouble(), rotated.Y.ToDouble(), rotated.Z.ToDouble());
            if (!IsFinite(candidate))
            {
                return false;
            }

            cameraSpace = candidate;
            return true;
        }

        /// <summary>
        /// Tries to linearly project a camera-relative position and physical scale.
        /// </summary>
        /// <param name="cameraSpace">A logical position already expressed relative to the camera.</param>
        /// <param name="physicalScale">The object's logical physical scale.</param>
        /// <param name="scaleLevel">The base-two Scale Level.</param>
        /// <param name="renderPosition">The projected render position, or zero on failure.</param>
        /// <param name="renderScale">The projected render scale, or zero on failure.</param>
        /// <returns><see langword="true"/> when all inputs and outputs are finite.</returns>
        public static bool TryProjectLinear(
            double3 cameraSpace,
            double physicalScale,
            double scaleLevel,
            out double3 renderPosition,
            out double renderScale)
        {
            renderPosition = double3.zero;
            renderScale = 0.0;
            if (!IsFinite(cameraSpace) ||
                !IsFinite(physicalScale) ||
                !TryGetUnitSize(scaleLevel, out double unitSize))
            {
                return false;
            }

            double3 positionCandidate = cameraSpace / unitSize;
            double scaleCandidate = physicalScale / unitSize;
            if (!IsFinite(positionCandidate) || !IsFinite(scaleCandidate))
            {
                return false;
            }

            renderPosition = positionCandidate;
            renderScale = scaleCandidate;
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
        /// This is position-continuous at d = R but not derivative-continuous (see
        /// ScaleSpace_Plan Section D / I-2: whether to add a Transition Band around the
        /// boundary is an open design question, not decided here).
        /// <para>
        /// View Scale (M) is intentionally not a parameter here: it is applied by the caller
        /// (<see cref="ScaleSpace.ScaleSpaceRadialSettings"/>) as a uniform multiplier on the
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

        /// <summary>
        /// Tries to apply a purely logarithmic isotropic mapping:
        /// MapDistance = LogReferenceDistance * log2(d / LogReferenceDistance).
        /// d == 0 is a defined special value (returns zero) to avoid normalize(0)/log2(0).
        /// LogReferenceDistance is a distance-function reference and is intentionally a
        /// separate concept from Camera Near Clip (a Camera Space frustum plane); this
        /// function does not perform any near-clip test itself.
        /// <para>
        /// Known open issue (Phase 2 prototype, matches ScaleSpace_Plan Section 4.9 / I):
        /// for d &lt; LogReferenceDistance, MapDistance is negative, which flips the mapped
        /// direction relative to the true direction to the object. This mapping is only
        /// geometrically meaningful for d &gt;= LogReferenceDistance; callers are expected to
        /// apply a separate Near Clip test before distances this small are ever mapped here.
        /// How triangles that straddle the near plane should be handled is not solved by this
        /// prototype and is reported as an open item, per the instruction not to invent an
        /// undocumented fix for a problem the specification itself leaves unresolved.
        /// </para>
        /// </summary>
        /// <param name="relativePosition">The position relative to the projection origin.</param>
        /// <param name="logReferenceDistance">The positive finite log-mapping reference distance.</param>
        /// <param name="mappedPosition">The mapped position, or zero on failure.</param>
        /// <returns><see langword="true"/> when all inputs and outputs are finite.</returns>
        public static bool TryMapPureLogarithmic(
            double3 relativePosition,
            double logReferenceDistance,
            out double3 mappedPosition)
        {
            mappedPosition = double3.zero;
            if (!IsFinite(relativePosition) || !IsFinite(logReferenceDistance) || logReferenceDistance <= 0.0)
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

            // log2(d / L) computed in log-space from maximumComponent and scaledMagnitude
            // separately, so extremely large or small d does not overflow before the log.
            double logRatio =
                Math.Log(maximumComponent) - Math.Log(logReferenceDistance) + Math.Log(scaledMagnitude);
            double mappedDistance = logReferenceDistance * (logRatio * InverseNaturalLogOfTwo);

            if (!IsFinite(mappedDistance))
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
        /// Tries to reverse the PureLogarithmic mapping applied by
        /// <see cref="TryMapPureLogarithmic"/>. Valid for the intended usage regime
        /// (d &gt;= LogReferenceDistance, i.e. MapDistance &gt;= 0); see the known open issue
        /// documented on <see cref="TryMapPureLogarithmic"/> regarding d &lt; LogReferenceDistance.
        /// </summary>
        /// <param name="mappedPosition">The mapped position relative to the projection origin.</param>
        /// <param name="logReferenceDistance">The positive finite log-mapping reference distance used for the forward mapping.</param>
        /// <param name="relativePosition">The reconstructed relative position, or zero on failure.</param>
        /// <returns><see langword="true"/> when all inputs and outputs are finite.</returns>
        public static bool TryUnmapPureLogarithmic(
            double3 mappedPosition,
            double logReferenceDistance,
            out double3 relativePosition)
        {
            relativePosition = double3.zero;
            if (!IsFinite(mappedPosition) || !IsFinite(logReferenceDistance) || logReferenceDistance <= 0.0)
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

            // d = L * 2^(MapDistance / L)
            double exponent = mappedDistance / logReferenceDistance;
            double logD = Math.Log(logReferenceDistance) + (exponent * NaturalLogOfTwo);
            if (!IsFinite(logD) || logD > LogDoubleMaximum || logD < LogDoubleMinimum)
            {
                return false;
            }

            double d = Math.Exp(logD);
            if (!IsFinite(d) || d < 0.0)
            {
                return false;
            }

            double3 candidate = direction * d;
            if (!IsFinite(candidate))
            {
                return false;
            }

            relativePosition = candidate;
            return true;
        }

        /// <summary>
        /// Tries to compute the Canonical Unity Transform for a logical world pose: a
        /// Camera-independent approximation, based at the logical origin, for a shared Unity
        /// Transform (e.g. for plain Transform descendants, physics, or audio) that must not be
        /// synchronized back into the logical values (see ScaleSpace_Plan Section 4.10: "常時逆同期は禁止").
        /// Uses the same live <see cref="TryMapRadialLogarithmic"/> curve with an independent
        /// canonicalViewScale that is not tied to any particular ScaleCamera.
        /// <para>
        /// Approximation (deliberate, matches the live render path): like
        /// <c>ScaleGpuObjectData</c>/<c>ScaleSpaceTransforms.hlsl</c>, this applies a single isotropic
        /// scale factor ? MapDistance(d) / d, the tangential-direction ratio ? and leaves rotation
        /// unchanged, rather than separately applying the Jacobian's radial-direction derivative
        /// (d(MapDistance)/dd). A fully anisotropic Basis would generally require decomposing a
        /// general 3x3 matrix (which can include Shear once the object's local axes are not aligned
        /// with the radial direction) into Unity's simple TRS; that decomposition is not attempted
        /// here and is left as a documented, open refinement (ScaleSpace_Plan Section E).
        /// Composing pure rotation with uniform Scale, as <see cref="ScaleSpace.ScaleTransform"/>
        /// already does at every level, cannot itself introduce Shear or non-uniform Scale, so this
        /// approximation is exact except for the deliberately-omitted radial/tangential Jacobian
        /// asymmetry.
        /// </para>
        /// </summary>
        /// <param name="worldPosition">The logical world position.</param>
        /// <param name="worldRotation">The logical world rotation; normalized before use.</param>
        /// <param name="worldScale">The logical world uniform scale.</param>
        /// <param name="canonicalViewScale">The positive finite radial scale (S) for the canonical mapping.</param>
        /// <param name="canonicalPosition">The computed Canonical Unity position, or zero on failure.</param>
        /// <param name="canonicalRotation">The computed Canonical Unity rotation (equal to the normalized worldRotation), or identity on failure.</param>
        /// <param name="canonicalScale">The computed Canonical Unity uniform scale, or zero on failure.</param>
        /// <returns><see langword="true"/> when every input and output is finite.</returns>
        public static bool TryComputeCanonicalUnityTransform(
            double3 worldPosition,
            quaternion worldRotation,
            double worldScale,
            double canonicalViewScale,
            out double3 canonicalPosition,
            out quaternion canonicalRotation,
            out double canonicalScale)
        {
            canonicalPosition = double3.zero;
            canonicalRotation = quaternion.identity;
            canonicalScale = 0.0;

            if (!IsFinite(worldPosition) ||
                !IsFinite(worldScale) || worldScale <= 0.0 ||
                !IsFinite(canonicalViewScale) || canonicalViewScale <= 0.0 ||
                !TryGetInverseNormalizedQuaternion(worldRotation, out double4 inverseNormalizedRotation))
            {
                return false;
            }

            if (!TryGetScaledMagnitude(worldPosition, out double maximumComponent, out double scaledMagnitude))
            {
                return false;
            }

            double tangentialScaleFactor;
            if (maximumComponent == 0.0)
            {
                canonicalPosition = double3.zero;
                // d→0でのMapDistance(d)/dの解析的極限。S*log2(1+d/S)/d → 1/ln2 (d→0)。
                tangentialScaleFactor = InverseNaturalLogOfTwo;
            }
            else
            {
                if (!TryMapRadialLogarithmic(worldPosition, canonicalViewScale, out double3 mapped))
                {
                    return false;
                }

                double d = maximumComponent * scaledMagnitude;
                double mappedDistance = Math.Sqrt((mapped.x * mapped.x) + (mapped.y * mapped.y) + (mapped.z * mapped.z));
                tangentialScaleFactor = mappedDistance / d;
                canonicalPosition = mapped;
            }

            if (!IsFinite(tangentialScaleFactor) || tangentialScaleFactor <= 0.0)
            {
                return false;
            }

            double candidateScale = worldScale * tangentialScaleFactor;
            if (!IsFinite(candidateScale) || candidateScale <= 0.0)
            {
                return false;
            }

            // 前方（非反転）の正規化回転を、既存の逆正規化ヘルパーの結果を再反転して得る
            // （新しい並行の正規化実装を増やさず、既存のテスト済みロジックを再利用するため）。
            var normalizedRotation = new quaternion(
                (float)(-inverseNormalizedRotation.x),
                (float)(-inverseNormalizedRotation.y),
                (float)(-inverseNormalizedRotation.z),
                (float)inverseNormalizedRotation.w);
            if (!IsFinite(normalizedRotation.value))
            {
                return false;
            }

            canonicalRotation = normalizedRotation;
            canonicalScale = candidateScale;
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
