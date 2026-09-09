using System.Globalization;
using Omni.Logical;
using Omni.Units;

namespace Omni.Saturn
{
    /// <summary>粒子を固定小数点だけで解析的な軌道状態へ評価します。</summary>
    public static class SaturnOrbitEvaluator
    {
        public static SaturnParticleState Evaluate(
            SaturnDemoDefinition definition,
            in SaturnParticleRecord particle,
            Duration missionTime)
        {
            if (definition == null ||
                !definition.IsValid ||
                !SaturnMath.TryLerp(
                    definition.Ring.InnerRadius,
                    definition.Ring.OuterRadius,
                    particle.RadialFractionQ32,
                    out Scalar radius) ||
                radius <= Scalar.Zero)
            {
                return SaturnParticleState.Invalid;
            }

            int sector = SaturnOrbitKey.GetSectorIndex(particle.PackedOrbitKey);
            if (sector >= definition.Ring.SectorCount ||
                !definition.AngularVelocityLookup.TryEvaluate(
                    particle.RadialFractionQ32,
                    SaturnOrbitKey.GetOrbitClassQ16(particle.PackedOrbitKey),
                    out AngularVelocity angularVelocity) ||
                angularVelocity <= AngularVelocity.Zero ||
                angularVelocity > definition.Ring.MaximumAngularVelocity)
            {
                return SaturnParticleState.Invalid;
            }

            Angle initialPhase = Angle.FromSector(
                sector,
                particle.PhaseWithinSectorQ32,
                definition.Ring.SectorCount);
            if (!AngularVelocity.TryMultiply(
                    angularVelocity,
                    missionTime,
                    out Angle displacement))
            {
                return SaturnParticleState.Invalid;
            }

            Angle phase = Angle.Add(initialPhase, displacement);
            if (!SaturnMath.TryMultiplyQ31(
                    definition.Ring.VerticalHalfHeight,
                    particle.HeightFractionQ31,
                    out Scalar height) ||
                !phase.TrySinCos(out Scalar sine, out Scalar cosine) ||
                !Scalar.TryMultiply(cosine, radius, out Scalar x) ||
                !Scalar.TryMultiply(sine, radius, out Scalar z))
            {
                return SaturnParticleState.Invalid;
            }

            return new SaturnParticleState(
                radius,
                phase,
                height,
                x,
                z,
                angularVelocity,
                true);
        }

        public static SaturnParticleState Evaluate(
            SaturnDemoDefinition definition,
            in SaturnParticleRecord particle,
            double missionTimeSeconds)
        {
            return Duration.TryFromSeconds(missionTimeSeconds, out Duration missionTime)
                ? Evaluate(definition, particle, missionTime)
                : SaturnParticleState.Invalid;
        }
    }

    /// <summary>固定精度で評価済みの粒子状態です。</summary>
    public readonly struct SaturnParticleState
    {
        public Scalar Radius { get; }
        public Angle Phase { get; }
        public Scalar Height { get; }
        public Scalar X { get; }
        public Scalar Z { get; }
        public AngularVelocity AngularVelocity { get; }
        public bool IsValid { get; }

        public double RadiusMeters => ToDouble(this.Radius);
        public double PhaseRadians => this.Phase.ToRadians();
        public double HeightMeters => ToDouble(this.Height);
        public double XMeters => ToDouble(this.X);
        public double ZMeters => ToDouble(this.Z);
        public double AngularVelocityRadiansPerSecond =>
            this.AngularVelocity.TryToRadiansPerSecond(out double value) ? value : 0.0;

        internal SaturnParticleState(
            Scalar radius,
            Angle phase,
            Scalar height,
            Scalar x,
            Scalar z,
            AngularVelocity angularVelocity,
            bool isValid)
        {
            this.Radius = radius;
            this.Phase = phase;
            this.Height = height;
            this.X = x;
            this.Z = z;
            this.AngularVelocity = angularVelocity;
            this.IsValid = isValid;
        }

        public static SaturnParticleState Invalid => new SaturnParticleState(
            Scalar.Zero,
            Angle.Zero,
            Scalar.Zero,
            Scalar.Zero,
            Scalar.Zero,
            AngularVelocity.Zero,
            false);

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
}
