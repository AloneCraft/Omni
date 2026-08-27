using System;

namespace Omni.Saturn{
    /// <summary>
    /// 不変のSaturnDemoDefinitionとSequenceTimeからFrameStateを作る純粋評価器です。
    /// Assets/Scenes/Saturn/Saturn.unity のDirectorはこの出力を適用するだけであり、
    /// 前フレーム状態を読み書きしないため任意seek・逆再生・captureが決定的になります。
    /// </summary>
    public static class SaturnSequenceEvaluator{
        /// <summary>
        /// 指定ショー時刻の土星フレーム状態を評価します。
        /// </summary>
        /// <param name="definition">Saturn固有の不変Source of Truthです。nullまたは無効ならinvalid状態を返します。</param>
        /// <param name="sequenceTime">Standard 180秒ショー上の評価時刻です。非有限値ならinvalid状態を返します。</param>
        public static SaturnFrameState Evaluate(SaturnDemoDefinition definition,SaturnSequenceTime sequenceTime){
            if(definition==null||!definition.IsValid||!definition.Show.TryMapToMissionTime(sequenceTime,out double missionTimeSeconds)){
                return SaturnFrameState.Invalid(sequenceTime);
            }

            double window=definition.Ring.WindowMissionSeconds;
            double epochAsDouble=Math.Floor(missionTimeSeconds/window);
            if(!SaturnMath.IsFinite(epochAsDouble)||epochAsDouble<long.MinValue||epochAsDouble>long.MaxValue){
                return SaturnFrameState.Invalid(sequenceTime);
            }

            long epochKey=(long)epochAsDouble;
            double ringRotation=SaturnMath.NormalizeRadians(missionTimeSeconds*definition.Show.RingPresentationAngularVelocityRadiansPerSecond);
            return new SaturnFrameState(sequenceTime,missionTimeSeconds,epochKey,ringRotation,definition.ContentFingerprint,true);
        }
    }
}
