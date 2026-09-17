using Omni.Units;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// Core側のSequenceTimeを通信UIと音声へ適用するSaturn演出の統合点です。
    /// <para>
    /// 軌道・カメラ・粒子描画の評価結果には依存せず、同じSequenceTimeだけを入力に取ります。
    /// これによりcapture時の任意seek、逆順評価、通常再生のいずれでも字幕・立ち絵の状態を
    /// 再現でき、音声だけを前進イベントとして分離できます。
    /// </para>
    /// Scene: Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity の "Saturn Presentation" に付与します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnPresentationController:MonoBehaviour{
        [SerializeField]private SaturnPresentationDefinition m_Presentation;
        [SerializeField]private SaturnCaptionController m_Caption;
        [SerializeField]private SaturnSequenceAudioController m_Audio;

        private Duration m_CurrentSequenceTime;

        /// <summary>最後に適用したSequenceTimeです。</summary>
        public double CurrentSequenceTime{
            get{
                return this.m_CurrentSequenceTime.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>最後に適用した固定精度SequenceTimeです。</summary>
        public Duration CurrentSequenceTimeValue=>this.m_CurrentSequenceTime;

        /// <summary>現在の通信・字幕・BGM演出定義です。</summary>
        public SaturnPresentationDefinition Presentation{
            get{
                return this.m_Presentation;
            }
        }

        /// <summary>Scene Builderが演出コンポーネントを配線します。</summary>
        /// <param name="presentation">通信・BGMの演出定義。</param>
        /// <param name="caption">字幕・立ち絵表示先。</param>
        /// <param name="audio">BGM・通信WAV再生先。</param>
        public void Configure(SaturnPresentationDefinition presentation,SaturnCaptionController caption,SaturnSequenceAudioController audio){
            this.m_Presentation=presentation;
            this.m_Caption=caption;
            this.m_Audio=audio;
            this.ApplyProfile();
            if(this.m_Audio!=null){
                this.m_Audio.SetPresentationDefinition(presentation);
            }
        }

        /// <summary>通信・字幕・BGM演出定義を切り替えます。</summary>
        /// <param name="presentation">新しい演出定義。</param>
        public void SetPresentationDefinition(SaturnPresentationDefinition presentation){
            this.m_Presentation=presentation;
            this.ApplyProfile();
            if(this.m_Audio!=null){
                this.m_Audio.SetPresentationDefinition(presentation);
            }
        }

        /// <summary>
        /// 新しい前進再生を開始します。開始時刻にある通信キューは最初の評価で1度だけ発火します。
        /// </summary>
        /// <param name="sequenceTime">再生を開始するSequenceTime。</param>
        public void BeginNewPlayback(double sequenceTime=0.0){
            if(Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)){
                this.BeginNewPlayback(fixedTime);
            }
        }

        /// <summary>固定精度SequenceTimeから新しい前進再生を開始します。</summary>
        public void BeginNewPlayback(Duration sequenceTime){
            if(this.m_Audio!=null){
                this.m_Audio.BeginNewPlayback(sequenceTime);
            }

            this.Evaluate(sequenceTime,sequenceTime,true);
        }

        /// <summary>
        /// 指定時刻へseekして表示とBGMを同期します。通信WAVは再生しません。
        /// </summary>
        /// <param name="sequenceTime">seek先のSequenceTime。</param>
        public void SeekAndEvaluate(double sequenceTime){
            if(Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)){
                this.SeekAndEvaluate(fixedTime);
            }
        }

        /// <summary>固定精度SequenceTimeへseekして表示とBGMを同期します。</summary>
        public void SeekAndEvaluate(Duration sequenceTime){
            this.Evaluate(sequenceTime,sequenceTime,false);
        }

        /// <summary>
        /// 指定時刻の通信演出を適用します。通常再生では<paramref name="isForwardPlayback"/>をtrue、
        /// seek・逆再生・capture評価ではfalseにします。
        /// </summary>
        /// <param name="previousSequenceTime">直前に評価したSequenceTime。</param>
        /// <param name="sequenceTime">現在評価するSequenceTime。</param>
        /// <param name="isForwardPlayback">実時間の前進再生ならtrueです。</param>
        public void Evaluate(double previousSequenceTime,double sequenceTime,bool isForwardPlayback){
            if(!Duration.TryFromSeconds(previousSequenceTime,out Duration previousFixed)||
                !Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)){
                return;
            }

            this.Evaluate(previousFixed,fixedTime,isForwardPlayback);
        }

        /// <summary>固定精度SequenceTimeで通信演出を適用します。</summary>
        public void Evaluate(Duration previousSequenceTime,Duration sequenceTime,bool isForwardPlayback){
            this.m_CurrentSequenceTime=sequenceTime;
            SaturnPresentationFrame frame=SaturnPresentationEvaluator.Evaluate(this.m_Presentation,sequenceTime);
            if(this.m_Caption!=null){
                this.m_Caption.Apply(in frame);
            }

            if(this.m_Audio!=null){
                this.m_Audio.Evaluate(previousSequenceTime,sequenceTime,isForwardPlayback);
            }
        }

        private void ApplyProfile(){
            if(this.m_Caption==null){
                return;
            }

            VoicePresentationProfileAsset profile=this.m_Presentation==null?null:this.m_Presentation.VoiceProfile;
            SaturnAssetManifest manifest=this.m_Presentation==null?null:this.m_Presentation.AssetManifest;
            this.m_Caption.ApplyProfile(profile,manifest);
        }
    }
}
