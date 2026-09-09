using System;
using System.Globalization;
using System.Threading;
using Omni.Logical;
using Omni.Units;

namespace Omni.Saturn
{
    /// <summary>土星リングの固定精度形状と時間窓定義です。</summary>
    public readonly struct SaturnRingDefinition
    {
        public readonly Scalar InnerRadius;
        public readonly Scalar OuterRadius;
        public readonly Scalar VerticalHalfHeight;
        public readonly int AngularCellCount;
        public readonly int SectorCount;
        public readonly AngularVelocity MaximumAngularVelocity;
        public readonly Duration WindowMissionTime;

        public double InnerRadiusMeters => ToDouble(this.InnerRadius);
        public double OuterRadiusMeters => ToDouble(this.OuterRadius);
        public double VerticalHalfHeightMeters => ToDouble(this.VerticalHalfHeight);
        public double MaximumAngularVelocityRadiansPerSecond =>
            this.MaximumAngularVelocity.TryToRadiansPerSecond(out double value) ? value : 0.0;
        public double WindowMissionSeconds =>
            this.WindowMissionTime.TryToSeconds(out double value) ? value : 0.0;
        public double CellAngularWidthRadians => Angle.FromSector(
            1,
            0U,
            this.AngularCellCount).ToRadians();

        public bool IsValid =>
            this.InnerRadius > Scalar.Zero &&
            this.OuterRadius > this.InnerRadius &&
            this.VerticalHalfHeight >= Scalar.Zero &&
            this.AngularCellCount > 1 &&
            this.SectorCount > 0 &&
            this.MaximumAngularVelocity > AngularVelocity.Zero &&
            this.WindowMissionTime > Duration.Zero;

        public SaturnRingDefinition(
            Scalar innerRadius,
            Scalar outerRadius,
            Scalar verticalHalfHeight,
            int angularCellCount,
            int sectorCount,
            AngularVelocity maximumAngularVelocity)
        {
            if (innerRadius <= Scalar.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(innerRadius));
            }

            if (outerRadius <= innerRadius)
            {
                throw new ArgumentOutOfRangeException(nameof(outerRadius));
            }

            if (verticalHalfHeight < Scalar.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(verticalHalfHeight));
            }

            if (angularCellCount < 2 || angularCellCount > ushort.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(angularCellCount));
            }

            if (sectorCount < 1 || sectorCount > ushort.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(sectorCount));
            }

            if (maximumAngularVelocity <= AngularVelocity.Zero ||
                !AngularVelocity.TryCalculateHalfCellWindow(
                    angularCellCount,
                    maximumAngularVelocity,
                    out Duration window))
            {
                throw new ArgumentOutOfRangeException(nameof(maximumAngularVelocity));
            }

            this.InnerRadius = innerRadius;
            this.OuterRadius = outerRadius;
            this.VerticalHalfHeight = verticalHalfHeight;
            this.AngularCellCount = angularCellCount;
            this.SectorCount = sectorCount;
            this.MaximumAngularVelocity = maximumAngularVelocity;
            this.WindowMissionTime = window;
        }

        public SaturnRingDefinition(
            double innerRadiusMeters,
            double outerRadiusMeters,
            double verticalHalfHeightMeters,
            int angularCellCount,
            int sectorCount,
            double maximumAngularVelocityRadiansPerSecond)
            : this(
                ParseScalar(innerRadiusMeters, nameof(innerRadiusMeters)),
                ParseScalar(outerRadiusMeters, nameof(outerRadiusMeters)),
                ParseScalar(verticalHalfHeightMeters, nameof(verticalHalfHeightMeters)),
                angularCellCount,
                sectorCount,
                ParseAngularVelocity(
                    maximumAngularVelocityRadiansPerSecond,
                    nameof(maximumAngularVelocityRadiansPerSecond)))
        {
        }

        public static double CalculateWindowMissionSeconds(
            int angularCellCount,
            double maximumAngularVelocityRadiansPerSecond)
        {
            AngularVelocity velocity = ParseAngularVelocity(
                maximumAngularVelocityRadiansPerSecond,
                nameof(maximumAngularVelocityRadiansPerSecond));
            if (!AngularVelocity.TryCalculateHalfCellWindow(
                    angularCellCount,
                    velocity,
                    out Duration window) ||
                !window.TryToSeconds(out double seconds))
            {
                throw new ArgumentOutOfRangeException(nameof(maximumAngularVelocityRadiansPerSecond));
            }

            return seconds;
        }

        private static Scalar ParseScalar(double value, string parameterName)
        {
            if (!double.IsFinite(value) ||
                !Scalar.TryParse(
                    value.ToString("R", CultureInfo.InvariantCulture),
                    out Scalar result))
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }

            return result;
        }

        private static AngularVelocity ParseAngularVelocity(
            double value,
            string parameterName)
        {
            if (!AngularVelocity.TryFromRadiansPerSecond(value, out AngularVelocity result))
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }

            return result;
        }

        private static double ToDouble(in Scalar value)
        {
            return double.TryParse(
                value.ToString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double result)
                ? result
                : 0.0;
        }
    }

    /// <summary>Saturnデモの固定精度Source of Truthです。</summary>
    public sealed class SaturnDemoDefinition
    {
        private SaturnAngularVelocityLookup m_AngularVelocityLookup;
        public uint Seed { get; }
        public uint Revision { get; }
        public int ResidentParticleCount { get; }
        public SaturnRingDefinition Ring { get; }
        public SaturnShowDefinition Show { get; }
        public Scalar MinimumParticleSize { get; }
        public Scalar MaximumParticleSize { get; }
        public AngularVelocity MinimumSpinRate { get; }
        public AngularVelocity MaximumSpinRate { get; }
        public GravitationalParameter GravitationalParameter { get; }
        public Scalar GravitationalParameterScalar { get; }
        public ulong ContentFingerprint { get; }

        internal SaturnAngularVelocityLookup AngularVelocityLookup
        {
            get
            {
                SaturnAngularVelocityLookup current = this.m_AngularVelocityLookup;
                if (current != null)
                {
                    return current;
                }

                SaturnAngularVelocityLookup created =
                    SaturnAngularVelocityLookup.Build(this);
                Interlocked.CompareExchange(
                    ref this.m_AngularVelocityLookup,
                    created,
                    null);
                return this.m_AngularVelocityLookup;
            }
        }

        public float MinimumParticleSizeMeters => ToFloat(this.MinimumParticleSize);
        public float MaximumParticleSizeMeters => ToFloat(this.MaximumParticleSize);
        public float MinimumSpinRateRadiansPerSecond => ToFloat(this.MinimumSpinRate);
        public float MaximumSpinRateRadiansPerSecond => ToFloat(this.MaximumSpinRate);
        public double GravitationalParameterMetersCubedPerSecondSquared =>
            this.GravitationalParameter.TryToDouble(out double value) ? value : 0.0;

        public bool IsValid =>
            this.ResidentParticleCount > 0 &&
            this.Ring.IsValid &&
            this.Show != null &&
            this.MinimumParticleSize > Scalar.Zero &&
            this.MaximumParticleSize >= this.MinimumParticleSize &&
            this.MaximumSpinRate >= this.MinimumSpinRate &&
            !this.GravitationalParameter.IsZero &&
            this.GravitationalParameterScalar > Scalar.Zero;

        public SaturnDemoDefinition(
            uint seed,
            uint revision,
            int residentParticleCount,
            SaturnRingDefinition ring,
            SaturnShowDefinition show,
            Scalar minimumParticleSize,
            Scalar maximumParticleSize,
            AngularVelocity minimumSpinRate,
            AngularVelocity maximumSpinRate,
            GravitationalParameter gravitationalParameter)
        {
            if (residentParticleCount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(residentParticleCount));
            }

            if (!ring.IsValid)
            {
                throw new ArgumentException("リング定義が無効です。", nameof(ring));
            }

            if (show == null)
            {
                throw new ArgumentNullException(nameof(show));
            }

            if (minimumParticleSize <= Scalar.Zero ||
                maximumParticleSize < minimumParticleSize)
            {
                throw new ArgumentOutOfRangeException(nameof(minimumParticleSize));
            }

            if (maximumSpinRate < minimumSpinRate)
            {
                throw new ArgumentOutOfRangeException(nameof(minimumSpinRate));
            }

            if (!gravitationalParameter.TryToLogicalScalar(out Scalar mu) ||
                !AngularVelocity.TryFromKepler(
                    mu,
                    ring.InnerRadius,
                    out AngularVelocity physicalMaximum) ||
                ring.MaximumAngularVelocity < physicalMaximum)
            {
                throw new ArgumentException(
                    "最大角速度が内縁の軌道角速度を下回るか、μが表現範囲外です。",
                    nameof(ring));
            }

            this.Seed = seed;
            this.Revision = revision;
            this.ResidentParticleCount = residentParticleCount;
            this.Ring = ring;
            this.Show = show;
            this.MinimumParticleSize = minimumParticleSize;
            this.MaximumParticleSize = maximumParticleSize;
            this.MinimumSpinRate = minimumSpinRate;
            this.MaximumSpinRate = maximumSpinRate;
            this.GravitationalParameter = gravitationalParameter;
            this.GravitationalParameterScalar = mu;
            this.ContentFingerprint = SaturnContentFingerprint.Compute(this);
        }

        public SaturnDemoDefinition(
            uint seed,
            uint revision,
            int residentParticleCount,
            SaturnRingDefinition ring,
            SaturnShowDefinition show,
            float minimumParticleSizeMeters,
            float maximumParticleSizeMeters,
            float minimumSpinRateRadiansPerSecond,
            float maximumSpinRateRadiansPerSecond,
            double gravitationalParameterMetersCubedPerSecondSquared)
            : this(
                seed,
                revision,
                residentParticleCount,
                ring,
                show,
                ParseScalar(minimumParticleSizeMeters, nameof(minimumParticleSizeMeters)),
                ParseScalar(maximumParticleSizeMeters, nameof(maximumParticleSizeMeters)),
                ParseVelocity(
                    minimumSpinRateRadiansPerSecond,
                    nameof(minimumSpinRateRadiansPerSecond)),
                ParseVelocity(
                    maximumSpinRateRadiansPerSecond,
                    nameof(maximumSpinRateRadiansPerSecond)),
                ParseMu(
                    gravitationalParameterMetersCubedPerSecondSquared,
                    nameof(gravitationalParameterMetersCubedPerSecondSquared)))
        {
        }

        private static Scalar ParseScalar(float value, string parameterName)
        {
            if (!float.IsFinite(value) ||
                !Scalar.TryParse(
                    value.ToString("R", CultureInfo.InvariantCulture),
                    out Scalar result))
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }

            return result;
        }

        private static AngularVelocity ParseVelocity(float value, string parameterName)
        {
            if (!AngularVelocity.TryFromRadiansPerSecond(value, out AngularVelocity result))
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }

            return result;
        }

        private static GravitationalParameter ParseMu(double value, string parameterName)
        {
            if (!double.IsFinite(value) ||
                !GravitationalParameter.TryFromMetersCubedPerSecondSquared(
                    value.ToString("R", CultureInfo.InvariantCulture),
                    out GravitationalParameter result))
            {
                throw new ArgumentOutOfRangeException(parameterName);
            }

            return result;
        }

        private static float ToFloat(in Scalar value)
        {
            return value.TryToFloat(out float result) ? result : 0.0f;
        }

        private static float ToFloat(in AngularVelocity value)
        {
            return value.TryToRadiansPerSecond(out double result)
                ? (float)result
                : 0.0f;
        }
    }
}
