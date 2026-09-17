using System;
using Omni.Units;

namespace Omni.Saturn
{
    /// <summary>Standardショー上の固定精度評価時刻です。</summary>
    public readonly struct SaturnSequenceTime : IEquatable<SaturnSequenceTime>
    {
        public readonly Duration Value;

        public SaturnSequenceTime(Duration value)
        {
            this.Value = value;
        }

        /// <summary>Unity・benchmark境界用の互換コンストラクターです。</summary>
        public SaturnSequenceTime(double seconds)
        {
            if (!Duration.TryFromSeconds(seconds, out this.Value))
            {
                this.Value = Duration.Zero;
            }
        }

        /// <summary>表示境界用の秒値です。CPUの正本ではありません。</summary>
        public double Seconds => this.Value.TryToSeconds(out double value) ? value : 0.0;

        public bool Equals(SaturnSequenceTime other) => this.Value.Equals(other.Value);
        public override bool Equals(object obj) => obj is SaturnSequenceTime other && this.Equals(other);
        public override int GetHashCode() => this.Value.GetHashCode();
    }

    /// <summary>Saturnショー全体の固定精度時刻写像です。</summary>
    public sealed class SaturnShowDefinition
    {
        public Duration Duration { get; }
        public TimeScale MissionTimeScale { get; }
        public Duration MissionStart { get; }
        public AngularVelocity RingPresentationAngularVelocity { get; }

        public double DurationSeconds => this.Duration.TryToSeconds(out double value) ? value : 0.0;
        public double MissionSecondsPerSequenceSecond =>
            this.MissionTimeScale.TryToDouble(out double value) ? value : 0.0;
        public double MissionStartSeconds =>
            this.MissionStart.TryToSeconds(out double value) ? value : 0.0;
        public double RingPresentationAngularVelocityRadiansPerSecond =>
            this.RingPresentationAngularVelocity.TryToRadiansPerSecond(out double value) ? value : 0.0;

        public SaturnShowDefinition(
            Duration duration,
            TimeScale missionTimeScale,
            Duration missionStart,
            AngularVelocity ringPresentationAngularVelocity)
        {
            if (duration <= Duration.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(duration));
            }

            if (missionTimeScale <= TimeScale.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(missionTimeScale));
            }

            this.Duration = duration;
            this.MissionTimeScale = missionTimeScale;
            this.MissionStart = missionStart;
            this.RingPresentationAngularVelocity = ringPresentationAngularVelocity;
        }

        public SaturnShowDefinition(
            double durationSeconds,
            double missionSecondsPerSequenceSecond,
            double missionStartSeconds,
            double ringPresentationAngularVelocityRadiansPerSecond)
        {
            if (!Duration.TryFromSeconds(durationSeconds, out Duration duration) ||
                duration <= Duration.Zero ||
                !TimeScale.TryFromDouble(missionSecondsPerSequenceSecond, out TimeScale timeScale) ||
                timeScale <= TimeScale.Zero ||
                !Duration.TryFromSeconds(missionStartSeconds, out Duration missionStart) ||
                !AngularVelocity.TryFromRadiansPerSecond(
                    ringPresentationAngularVelocityRadiansPerSecond,
                    out AngularVelocity angularVelocity))
            {
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            }

            this.Duration = duration;
            this.MissionTimeScale = timeScale;
            this.MissionStart = missionStart;
            this.RingPresentationAngularVelocity = angularVelocity;
        }

        public bool TryMapToMissionTime(
            in SaturnSequenceTime sequenceTime,
            out Duration missionTime)
        {
            Duration clamped = sequenceTime.Value < Duration.Zero
                ? Duration.Zero
                : sequenceTime.Value > this.Duration
                    ? this.Duration
                    : sequenceTime.Value;
            if (!Duration.TryScale(clamped, this.MissionTimeScale, out Duration scaled) ||
                !Duration.TryAdd(this.MissionStart, scaled, out missionTime))
            {
                missionTime = Duration.Zero;
                return false;
            }

            return true;
        }

        public bool TryMapToMissionTime(
            in SaturnSequenceTime sequenceTime,
            out double missionTimeSeconds)
        {
            missionTimeSeconds = 0.0;
            return this.TryMapToMissionTime(sequenceTime, out Duration missionTime) &&
                missionTime.TryToSeconds(out missionTimeSeconds);
        }
    }

    /// <summary>純粋な固定精度時刻評価の出力です。</summary>
    public readonly struct SaturnFrameState
    {
        public SaturnSequenceTime SequenceTime { get; }
        public Duration MissionTime { get; }
        public long EpochKey { get; }
        public Angle RingRotation { get; }
        public ulong ContentFingerprint { get; }
        public bool IsValid { get; }

        public double MissionTimeSeconds =>
            this.MissionTime.TryToSeconds(out double value) ? value : 0.0;
        public double RingRotationRadians => this.RingRotation.ToRadians();

        internal SaturnFrameState(
            SaturnSequenceTime sequenceTime,
            Duration missionTime,
            long epochKey,
            Angle ringRotation,
            ulong contentFingerprint,
            bool isValid)
        {
            this.SequenceTime = sequenceTime;
            this.MissionTime = missionTime;
            this.EpochKey = epochKey;
            this.RingRotation = ringRotation;
            this.ContentFingerprint = contentFingerprint;
            this.IsValid = isValid;
        }

        public static SaturnFrameState Invalid(SaturnSequenceTime sequenceTime)
        {
            return new SaturnFrameState(
                sequenceTime,
                Duration.Zero,
                long.MinValue,
                Angle.Zero,
                0UL,
                false);
        }
    }
}
