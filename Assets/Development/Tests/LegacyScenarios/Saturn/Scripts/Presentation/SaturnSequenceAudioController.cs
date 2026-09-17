using System.Collections.Generic;
using Omni.Units;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// BGMをSequenceTimeへ同期し、通信WAVを前進時の開始点通過だけで鳴らします。
    /// <para>
    /// seek・逆再生はBGM位置を同期するだけで、すでに発火した通信を再発火しません。
    /// 音源は<see cref="SaturnAssetManifest"/>の事前生成AudioClipだけを参照し、実行中の
    /// VOICEVOX通信・音声モデル読み込み・ネットワーク取得を一切行いません。
    /// </para>
    /// Scene: Saturnシーンの "Saturn Audio" に付与します。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnSequenceAudioController:MonoBehaviour{
        [SerializeField]private SaturnPresentationDefinition m_Presentation;
        [SerializeField]private AudioSource m_BackgroundMusicSource;
        [SerializeField]private AudioSource m_VoiceSource;

        private readonly HashSet<int> m_FiredVoiceCueIndices=new HashSet<int>();
        private bool m_IsNewPlayback=true;
        private Duration m_NewPlaybackStartExclusive=Duration.Zero;
        private int m_BgmResynchronizationCount;
        private int m_VoiceCueFireCount;
        private int m_VoiceCueSuppressedCount;
        private int m_MissingAssetCount;

        /// <summary>seekまたはclip差し替えでBGM位置を再同期した回数です。</summary>
        public int BgmResynchronizationCount{
            get{
                return this.m_BgmResynchronizationCount;
            }
        }

        /// <summary>この再生セッションで実際に発火した通信WAV数です。</summary>
        public int VoiceCueFireCount{
            get{
                return this.m_VoiceCueFireCount;
            }
        }

        /// <summary>二重再生を防ぐため抑止した通信発火数です。</summary>
        public int VoiceCueSuppressedCount{
            get{
                return this.m_VoiceCueSuppressedCount;
            }
        }

        /// <summary>資産台帳から再生対象を解決できなかった回数です。</summary>
        public int MissingAssetCount{
            get{
                return this.m_MissingAssetCount;
            }
        }

        /// <summary>Scene Builderが定義とAudioSourceを配線します。</summary>
        /// <param name="presentation">通信・BGMの演出定義。</param>
        /// <param name="backgroundMusicSource">2D BGM用AudioSource。</param>
        /// <param name="voiceSource">2D通信WAV用AudioSource。</param>
        public void Configure(SaturnPresentationDefinition presentation,AudioSource backgroundMusicSource,AudioSource voiceSource){
            this.m_Presentation=presentation;
            this.m_BackgroundMusicSource=backgroundMusicSource;
            this.m_VoiceSource=voiceSource;
            this.ResetPlaybackSession();
        }

        /// <summary>通信・BGMの演出定義を差し替えます。</summary>
        /// <param name="presentation">新しい演出定義。</param>
        public void SetPresentationDefinition(SaturnPresentationDefinition presentation){
            if(this.m_Presentation==presentation){
                return;
            }

            this.m_Presentation=presentation;
            this.ResetPlaybackSession();
        }

        /// <summary>
        /// 新しい前進再生を開始します。既発火通信をクリアし、最初のEvaluateで開始時刻の
        /// キューを発火対象にします。seekではこのメソッドを呼びません。
        /// </summary>
        public void BeginNewPlayback(double sequenceTime=0.0){
            if(Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)){
                this.BeginNewPlayback(fixedTime);
            }
        }

        /// <summary>固定精度SequenceTimeから新しい前進再生を開始します。</summary>
        public void BeginNewPlayback(Duration sequenceTime){
            this.ResetPlaybackSession(sequenceTime);
        }

        /// <summary>
        /// 指定区間の音声副作用を反映します。呼び出し側が前進かseek／逆再生かを明示し、
        /// 時刻の大小をこのコンポーネントが推測しないようにします。
        /// </summary>
        /// <param name="previousSequenceTime">直前に評価したSequenceTime。</param>
        /// <param name="sequenceTime">現在評価するSequenceTime。</param>
        /// <param name="isForwardPlayback">実時間の前進再生であればtrue。seek・逆再生ではfalse。</param>
        public void Evaluate(double previousSequenceTime,double sequenceTime,bool isForwardPlayback){
            if(!Duration.TryFromSeconds(previousSequenceTime,out Duration previousFixed)||
                !Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)){
                return;
            }

            this.Evaluate(previousFixed,fixedTime,isForwardPlayback);
        }

        /// <summary>固定精度区間の音声副作用を反映します。</summary>
        public void Evaluate(Duration previousSequenceTime,Duration sequenceTime,bool isForwardPlayback){
            this.SyncBackgroundMusic(sequenceTime);
            if(!isForwardPlayback||sequenceTime<previousSequenceTime){
                if(!isForwardPlayback){
                    this.m_IsNewPlayback=false;
                }

                return;
            }

            Duration startExclusive=this.m_IsNewPlayback?this.m_NewPlaybackStartExclusive:previousSequenceTime;
            this.m_IsNewPlayback=false;
            this.FireForwardVoiceCues(startExclusive,sequenceTime);
        }

        /// <summary>AudioSourceを停止します。Scene unload・Disable時の明示的な後始末に使います。</summary>
        public void StopAll(){
            if(this.m_BackgroundMusicSource!=null){
                this.m_BackgroundMusicSource.Stop();
            }

            if(this.m_VoiceSource!=null){
                this.m_VoiceSource.Stop();
            }
        }

        private void OnDisable(){
            this.StopAll();
        }

        private void SyncBackgroundMusic(Duration sequenceTime){
            if(this.m_BackgroundMusicSource==null||this.m_Presentation==null){
                return;
            }

            if(!this.m_Presentation.TryResolveBackgroundMusic(out AudioClip clip)||clip.length<=0.0f){
                this.m_MissingAssetCount++;
                this.m_BackgroundMusicSource.Stop();
                return;
            }

            bool clipChanged=this.m_BackgroundMusicSource.clip!=clip;
            if(clipChanged){
                this.m_BackgroundMusicSource.Stop();
                this.m_BackgroundMusicSource.clip=clip;
            }

            this.m_BackgroundMusicSource.volume=this.m_Presentation.BackgroundMusicVolume;
            this.m_BackgroundMusicSource.loop=this.m_Presentation.LoopBackgroundMusic;
            if(!sequenceTime.TryToSeconds(out double sequenceTimeSeconds)){
                return;
            }

            if(!this.m_Presentation.LoopBackgroundMusic&&sequenceTimeSeconds>=clip.length){
                this.m_BackgroundMusicSource.Stop();
                return;
            }

            double targetTime=ResolveBgmTime(sequenceTimeSeconds,clip.length,this.m_Presentation.LoopBackgroundMusic);
            double tolerance=this.m_Presentation.BgmSeekToleranceSeconds;
            if(tolerance<0.0){
                tolerance=0.0;
            }

            bool needsResynchronization=clipChanged||!this.m_BackgroundMusicSource.isPlaying||
                System.Math.Abs(this.m_BackgroundMusicSource.time-targetTime)>tolerance;
            if(!needsResynchronization){
                return;
            }

            this.m_BackgroundMusicSource.time=(float)targetTime;
            // 再生中にPlayを重ねるとseek直後の位置を先頭へ戻すため、停止中だけ開始します。
            if(!this.m_BackgroundMusicSource.isPlaying){
                this.m_BackgroundMusicSource.Play();
            }

            this.m_BgmResynchronizationCount++;
        }

        private void FireForwardVoiceCues(Duration startExclusive,Duration endInclusive){
            if(this.m_Presentation==null||this.m_VoiceSource==null){
                return;
            }

            for(int i=0;i<this.m_Presentation.VoiceCueCount;i++){
                if(!this.m_Presentation.TryGetVoiceCue(i,out SaturnVoiceCue cue)||
                    cue.StartSequenceTime<=startExclusive||
                    cue.StartSequenceTime>endInclusive){
                    continue;
                }

                if(!this.m_FiredVoiceCueIndices.Add(i)){
                    this.m_VoiceCueSuppressedCount++;
                    continue;
                }

                VoicePresentationLineResolver.Resolve(this.m_Presentation.VoiceProfile,in cue,out string generatedWavAssetId,out _,out float volume,out _);
                if(this.m_Presentation.AssetManifest==null||!this.m_Presentation.AssetManifest.TryGetEntry(generatedWavAssetId,out SaturnAssetManifestEntry entry)||entry.Kind!=SaturnAssetKind.GeneratedVoiceWav||!(entry.Asset is AudioClip clip)){
                    this.m_MissingAssetCount++;
                    continue;
                }

                this.m_VoiceSource.PlayOneShot(clip,volume);
                this.m_VoiceCueFireCount++;
            }
        }

        private void ResetPlaybackSession(double sequenceTime=0.0){
            if(Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)){
                this.ResetPlaybackSession(fixedTime);
            }
        }

        private void ResetPlaybackSession(Duration sequenceTime){
            this.m_FiredVoiceCueIndices.Clear();
            this.m_IsNewPlayback=true;
            Duration.TryFromSeconds("0.000000001",out Duration epsilon);
            this.m_NewPlaybackStartExclusive=Duration.TrySubtract(sequenceTime,epsilon,out Duration before)
                ?before
                :sequenceTime;
            this.m_BgmResynchronizationCount=0;
            this.m_VoiceCueFireCount=0;
            this.m_VoiceCueSuppressedCount=0;
            this.m_MissingAssetCount=0;
        }

        private static double ResolveBgmTime(double sequenceTime,double clipLength,bool loop){
            if(sequenceTime<0.0){
                return 0.0;
            }

            if(loop){
                double wrapped=sequenceTime%clipLength;
                return wrapped<0.0?wrapped+clipLength:wrapped;
            }

            double finalSample=Mathf.Max(0.0f,(float)(clipLength-0.001));
            return System.Math.Min(sequenceTime,finalSample);
        }

    }
}
