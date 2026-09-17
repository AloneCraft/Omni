using Omni.Units;

namespace Omni.Saturn
{
    /// <summary>定義とSequenceTimeから固定精度FrameStateを作る純粋評価器です。</summary>
    public static class SaturnSequenceEvaluator
    {
        public static SaturnFrameState Evaluate(
            SaturnDemoDefinition definition,
            SaturnSequenceTime sequenceTime)
        {
            if (definition == null ||
                !definition.IsValid ||
                !definition.Show.TryMapToMissionTime(
                    sequenceTime,
                    out Duration missionTime) ||
                !Duration.TryDivideToFloor(
                    missionTime,
                    definition.Ring.WindowMissionTime,
                    out long epochKey) ||
                !AngularVelocity.TryMultiply(
                    definition.Show.RingPresentationAngularVelocity,
                    missionTime,
                    out Angle ringRotation))
            {
                return SaturnFrameState.Invalid(sequenceTime);
            }

            return new SaturnFrameState(
                sequenceTime,
                missionTime,
                epochKey,
                ringRotation,
                definition.ContentFingerprint,
                true);
        }
    }
}
