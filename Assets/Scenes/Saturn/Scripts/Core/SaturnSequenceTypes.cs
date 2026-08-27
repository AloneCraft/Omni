using System;

namespace Omni.Saturn{
    /// <summary>
    /// Standard 180秒ショー上の評価時刻です。時刻値だけを保持し、再生状態や
    /// Unity Objectを持たないため、任意seek・逆再生でも同じ入力を作れます。
    /// </summary>
    public readonly struct SaturnSequenceTime:IEquatable<SaturnSequenceTime>{
        /// <summary>ショー開始からの秒数です。非有限値は評価側がinvalidとして扱います。</summary>
        public readonly double Seconds;

        /// <summary>
        /// 時刻を作ります。
        /// </summary>
        /// <param name="seconds">ショー開始からの秒数。負値は評価時に0へクランプされます。</param>
        public SaturnSequenceTime(double seconds){
            this.Seconds=seconds;
        }

        /// <inheritdoc/>
        public bool Equals(SaturnSequenceTime other){
            return BitConverter.DoubleToInt64Bits(this.Seconds)==BitConverter.DoubleToInt64Bits(other.Seconds);
        }

        /// <inheritdoc/>
        public override bool Equals(object obj){
            return obj is SaturnSequenceTime other&&this.Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode(){
            return BitConverter.DoubleToInt64Bits(this.Seconds).GetHashCode();
        }
    }

    /// <summary>
    /// Saturnデモのショー全体に関する時刻写像の不変定義です。
    /// Assets/Scenes/Saturn/Saturn.unity のShow Controllerは、この定義をAssetから
    /// 作った後に純粋評価へ渡すだけで、180秒の任意時刻を再現できます。
    /// </summary>
    public sealed class SaturnShowDefinition{
        /// <summary>ショーの尺（秒）です。v1 Standardは180秒です。</summary>
        public double DurationSeconds{get;}

        /// <summary>SequenceTimeの1秒を何mission秒へ進めるかの倍率です。</summary>
        public double MissionSecondsPerSequenceSecond{get;}

        /// <summary>SequenceTime=0に対応するmission time（秒）です。</summary>
        public double MissionStartSeconds{get;}

        /// <summary>Macroリングの演出回転速度（rad/mission秒）です。</summary>
        public double RingPresentationAngularVelocityRadiansPerSecond{get;}

        /// <summary>
        /// ショーの時刻写像を作ります。
        /// </summary>
        /// <param name="durationSeconds">ショー尺（秒）。0より大きい有限値を渡します。</param>
        /// <param name="missionSecondsPerSequenceSecond">Sequence秒からmission秒への正の倍率です。</param>
        /// <param name="missionStartSeconds">ショー先頭のmission time（秒）。有限値を渡します。</param>
        /// <param name="ringPresentationAngularVelocityRadiansPerSecond">Macroリング演出の角速度（rad/mission秒）。有限値を渡します。</param>
        public SaturnShowDefinition(double durationSeconds,double missionSecondsPerSequenceSecond,double missionStartSeconds,double ringPresentationAngularVelocityRadiansPerSecond){
            if(!SaturnMath.IsFinite(durationSeconds)||durationSeconds<=0.0){
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            }

            if(!SaturnMath.IsFinite(missionSecondsPerSequenceSecond)||missionSecondsPerSequenceSecond<=0.0){
                throw new ArgumentOutOfRangeException(nameof(missionSecondsPerSequenceSecond));
            }

            if(!SaturnMath.IsFinite(missionStartSeconds)){
                throw new ArgumentOutOfRangeException(nameof(missionStartSeconds));
            }

            if(!SaturnMath.IsFinite(ringPresentationAngularVelocityRadiansPerSecond)){
                throw new ArgumentOutOfRangeException(nameof(ringPresentationAngularVelocityRadiansPerSecond));
            }

            this.DurationSeconds=durationSeconds;
            this.MissionSecondsPerSequenceSecond=missionSecondsPerSequenceSecond;
            this.MissionStartSeconds=missionStartSeconds;
            this.RingPresentationAngularVelocityRadiansPerSecond=ringPresentationAngularVelocityRadiansPerSecond;
        }

        /// <summary>
        /// SequenceTimeをショー範囲にクランプしてmission timeへ変換します。
        /// </summary>
        /// <param name="sequenceTime">ショー上の評価時刻。非有限値ならfalseです。</param>
        /// <param name="missionTimeSeconds">求めたmission time（秒）。失敗時は0です。</param>
        public bool TryMapToMissionTime(in SaturnSequenceTime sequenceTime,out double missionTimeSeconds){
            missionTimeSeconds=0.0;
            if(!SaturnMath.IsFinite(sequenceTime.Seconds)){
                return false;
            }

            double clamped=SaturnMath.Clamp(sequenceTime.Seconds,0.0,this.DurationSeconds);
            missionTimeSeconds=this.MissionStartSeconds+clamped*this.MissionSecondsPerSequenceSecond;
            return SaturnMath.IsFinite(missionTimeSeconds);
        }
    }

    /// <summary>
    /// 純粋な時刻評価の出力です。FrameStateそのものは派生物であり、
    /// Assets/Scenes/Saturn/Saturn.unity のRuntimeがLogicalTransform、BRG、字幕へ適用します。
    /// </summary>
    public readonly struct SaturnFrameState{
        /// <summary>入力として評価したショー時刻です。</summary>
        public SaturnSequenceTime SequenceTime{get;}

        /// <summary>軌道とepoch索引に渡すmission time（秒）です。</summary>
        public double MissionTimeSeconds{get;}

        /// <summary>現在mission timeが属する時間窓のキーです。</summary>
        public long EpochKey{get;}

        /// <summary>Macroリングへ適用する正規化済み回転角（rad）です。</summary>
        public double RingRotationRadians{get;}

        /// <summary>全Resident粒子レコードに対する固定内容fingerprintです。</summary>
        public ulong ContentFingerprint{get;}

        /// <summary>有効な定義と有限時刻から評価できたかを示します。</summary>
        public bool IsValid{get;}

        internal SaturnFrameState(SaturnSequenceTime sequenceTime,double missionTimeSeconds,long epochKey,double ringRotationRadians,ulong contentFingerprint,bool isValid){
            this.SequenceTime=sequenceTime;
            this.MissionTimeSeconds=missionTimeSeconds;
            this.EpochKey=epochKey;
            this.RingRotationRadians=ringRotationRadians;
            this.ContentFingerprint=contentFingerprint;
            this.IsValid=isValid;
        }

        /// <summary>評価不能な入力に対するfail-open用の無効状態です。</summary>
        public static SaturnFrameState Invalid(SaturnSequenceTime sequenceTime){
            return new SaturnFrameState(sequenceTime,0.0,long.MinValue,0.0,0UL,false);
        }
    }
}
