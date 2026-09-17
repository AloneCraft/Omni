using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>
    /// BGMと効果音を再生します。クリップはすべてSerializeFieldなので、
    /// 音源の差し替えはInspectorでの入れ替えだけで完了します。
    /// <para>
    /// 音源が未設定でもデモは破綻せず、無音で進行します（素材の到着を待たずに
    /// 演出の作り込みを進められるようにするためです）。
    /// </para>
    /// シーン: Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity の "Galaxy Audio" に付きます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GalaxyAudioController:MonoBehaviour{
        [SerializeField]private AudioSource m_MusicSource;
        [SerializeField]private AudioSource m_EffectSource;
        [SerializeField]private AudioClip m_WhooshClip;
        [SerializeField]private AudioClip m_ImpactClip;
        [SerializeField]private AudioClip m_RumbleClip;
        [SerializeField]private float m_EffectVolume=0.8f;

        private float m_MusicBaseVolume=0.7f;

        /// <summary>
        /// シーン生成時にAudioSourceを配線します。GalaxySceneBuilderから呼びます。
        /// </summary>
        /// <param name="musicSource">BGM用（2D、ループなし）。</param>
        /// <param name="effectSource">効果音用（2D、PlayOneShot）。</param>
        public void Configure(AudioSource musicSource,AudioSource effectSource){
            this.m_MusicSource=musicSource;
            this.m_EffectSource=effectSource;
        }

        /// <summary>
        /// BGMを先頭から再生します。クリップがnullなら何もしません。
        /// </summary>
        /// <param name="clip">BGMクリップ。</param>
        /// <param name="volume">音量(0〜1)。</param>
        public void PlayMusic(AudioClip clip,float volume){
            this.m_MusicBaseVolume=volume;
            if(this.m_MusicSource==null||clip==null){
                return;
            }

            this.m_MusicSource.clip=clip;
            this.m_MusicSource.volume=volume;
            this.m_MusicSource.loop=false;
            this.m_MusicSource.Play();
        }

        /// <summary>
        /// デモ終端に向けてBGMをフェードアウトさせます。毎フレーム呼ばれる前提です。
        /// </summary>
        /// <param name="timeSeconds">現在の再生時刻。</param>
        /// <param name="totalDuration">デモ全体の尺。</param>
        /// <param name="fadeOutSeconds">フェードアウトの秒数。</param>
        public void UpdateMusicFade(double timeSeconds,double totalDuration,double fadeOutSeconds){
            if(this.m_MusicSource==null||fadeOutSeconds<=0.0||totalDuration<=0.0){
                return;
            }

            double remaining=totalDuration-timeSeconds;
            if(remaining>=fadeOutSeconds){
                this.m_MusicSource.volume=this.m_MusicBaseVolume;
                return;
            }

            if(remaining<0.0){
                remaining=0.0;
            }

            this.m_MusicSource.volume=this.m_MusicBaseVolume*(float)(remaining/fadeOutSeconds);
        }

        /// <summary>
        /// 効果音キューを1度だけ鳴らします。
        /// </summary>
        /// <param name="cue">鳴らす効果音。<see cref="GalaxySoundCue.None"/>なら何もしません。</param>
        public void FireCue(GalaxySoundCue cue){
            if(this.m_EffectSource==null||cue==GalaxySoundCue.None){
                return;
            }

            AudioClip clip=null;
            if(cue==GalaxySoundCue.Whoosh){
                clip=this.m_WhooshClip;
            }else if(cue==GalaxySoundCue.Impact){
                clip=this.m_ImpactClip;
            }else if(cue==GalaxySoundCue.Rumble){
                clip=this.m_RumbleClip;
            }

            if(clip!=null){
                this.m_EffectSource.PlayOneShot(clip,this.m_EffectVolume);
            }
        }
    }
}
