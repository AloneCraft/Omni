using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria の後処理（URP の Volume。夜の灯り・名所の照らし上げ・金の縁・主星の照り返しのにじみと、暗さへの目の順応の露出）。
    /// ブルームは URP の Bloom を使います（全画面の描画だけでコンピュートを使わないので、WebGPU でも同じ経路で動く）。
    /// WebGPU（Web の Player）では、縮小を 1/4・反復を 4 回に落として軽くします。
    /// 露出は Color Adjustments の Post Exposure（EV）です（<see cref="SetExposure"/>。AsteriaShading が毎フレーム書く）。
    /// Post Exposure は Bloom を足した後、トーンマップの前に線形の倍率で掛かるので、空・大気・雲・地表・構造物・ブラックホールの全部に、トーンマップ前の線形値で同じ倍率が掛かります。
    /// トーンマップは品質ごとの既定の Volume のもの（PC High は ACES、Web の Mobile High は Neutral。Asteria のプロファイルは上書きしない）で、画面の明るさはそれを通った非線形の値です。
    /// Asteria の Color Adjustments は Post Exposure だけを上書きします（<see cref="ConfigureExposureOverride"/>）。コントラスト・色・彩度は品質の既定の Volume のまま
    /// （Mobile High の色調整を、露出を使う間だけ中立に置き換えてしまわない）。
    /// 人工の灯りは EV 0 で見える値で作ってあるので、AsteriaShading が灯りの放射に 2^(−補償 × EV) を掛け（_AsteriaLandmarkGlow.z）、ここで Bloom のしきい値（線形）にも同じ倍率を掛けます。
    /// 書き込むのは Play 中の Volume の複製（共有の資産は書き換えない）だけで、Edit Mode の見た目は変わりません。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Volume))]
    public sealed class AsteriaPostProcess:MonoBehaviour{
        /// <summary>軽い設定の Bloom の反復の回数（WebGPU）。</summary>
        public const int LightIterations=4;
        /// <summary>これ未満の |EV| は 0 とみなし、Color Adjustments を無効にする（露出を使わない見た目と同じ画素にする）。</summary>
        private const float InactiveEv=1e-3f;

        [NonSerialized]private ColorAdjustments m_Color;
        [NonSerialized]private Bloom m_Bloom;
        /// <summary>
        /// Bloom の元のしきい値（ガンマ空間。URP が線形へ直して使う。Play 中の最初に Volume の複製から読む。負は未取得）。複製（Volume の実行時のプロファイル）は
        /// Play 中のスクリプトの再読込でも下げた値のまま残るので、読み直すと二重に下がる。そのため値を直列化して残す。Edit Mode では常に −1（未取得）で、Scene にも −1 で保存される。
        /// </summary>
        [SerializeField,HideInInspector]private float m_BaseBloomThreshold=-1f;
        [NonSerialized]private bool m_Ready;

        /// <summary>いま書いている露出（EV）。</summary>
        public float AppliedEv{get;private set;}

        /// <summary>いま使っている人工の灯りの倍率（2^(−補償 × EV)。Bloom のしきい値（線形）にも同じ倍率を掛ける）。</summary>
        public float AppliedLightsScale{get;private set;}=1f;

        private void Start(){
            if(Application.platform!=RuntimePlatform.WebGLPlayer){return;}
            var volume=this.GetComponent<Volume>();
            // profile は実行時の複製（共有の資産を書き換えない）
            if(volume!=null&&volume.profile!=null&&volume.profile.TryGet(out Bloom bloom)){
                bloom.downscale.Override(BloomDownscaleMode.Quarter);
                bloom.maxIterations.Override(LightIterations);
                bloom.highQualityFiltering.Override(false);
            }
        }

        /// <summary>
        /// 露出を EV で書きます（Play 中だけ）。lightsScale は人工の灯りの倍率（<see cref="LightsScale"/>）で、Bloom のしきい値（線形）にも同じ倍率を掛けます
        /// （灯りと一緒に下げるので、滲む灯りと滲みの割合は EV 0 と同じ）。|EV| が小さければ Color Adjustments を無効にし、Bloom も元のしきい値に戻します（露出を使わない見た目と画素まで同じ）。
        /// </summary>
        public void SetExposure(float ev,float lightsScale){
            if(this.m_Ready&&this.m_Color==null){this.m_Ready=false;}
            if(!this.EnsureOverrides()){return;}
            bool active=IsExposureActive(ev);
            if(!active){
                ev=0f;
                lightsScale=1f;
            }
            this.m_Color.active=active;
            this.m_Color.postExposure.Override(ev);
            if(this.m_Bloom!=null&&this.m_BaseBloomThreshold>=0f){
                this.m_Bloom.threshold.Override(active?BloomThreshold(this.m_BaseBloomThreshold,lightsScale):this.m_BaseBloomThreshold);
            }
            this.AppliedEv=ev;
            this.AppliedLightsScale=lightsScale;
        }

        /// <summary>この EV で Color Adjustments を有効にするか（|EV| が <see cref="InactiveEv"/> 以上。NaN は無効）。</summary>
        public static bool IsExposureActive(float ev)=>Mathf.Abs(ev)>=InactiveEv;

        /// <summary>人工の灯りの倍率 2^(−補償 × EV)（補償は 0〜1 に切る）。露出が無効（<see cref="IsExposureActive"/> が false）なら 1。</summary>
        public static float LightsScale(float ev,float compensation){
            return IsExposureActive(ev)?Mathf.Pow(2f,-Mathf.Clamp01(compensation)*ev):1f;
        }

        /// <summary>
        /// Bloom のしきい値（ガンマ空間。URP の Bloom の設定値）を、線形の値で scale 倍した値（URP は Mathf.GammaToLinearSpace で線形へ直して使う）。
        /// scale が 1 なら元のまま。
        /// </summary>
        public static float BloomThreshold(float baseThreshold,float scale){
            if(scale==1f){return baseThreshold;}
            return Mathf.LinearToGammaSpace(Mathf.GammaToLinearSpace(Mathf.Max(baseThreshold,0f))*Mathf.Max(scale,0f));
        }

        /// <summary>
        /// Color Adjustments を、Post Exposure だけを上書きする無効・0 EV の状態にします（AsteriaSceneBuilder の資産と、Play 中の複製の両方で使う）。
        /// 他の項目（コントラスト・色・色相・彩度）は上書きせず、品質の既定の Volume の値を通す。
        /// </summary>
        public static void ConfigureExposureOverride(ColorAdjustments color){
            if(color==null){throw new ArgumentNullException(nameof(color));}
            color.SetAllOverridesTo(false);
            color.postExposure.Override(0f);
            color.active=false;
        }

        /// <summary>Play 中の Volume の複製から Color Adjustments と Bloom を取り出します（無ければ足す）。</summary>
        private bool EnsureOverrides(){
            if(this.m_Ready){return true;}
            if(!Application.isPlaying){return false;}
            var volume=this.GetComponent<Volume>();
            if(volume==null){return false;}
            VolumeProfile profile=volume.profile;
            if(profile==null){return false;}
            if(!profile.TryGet(out this.m_Color)){
                // 資産に Color Adjustments が無い版（AsteriaSceneBuilder が足す前）でも動くよう、実行時に足す
                this.m_Color=profile.Add<ColorAdjustments>(false);
            }
            if(profile.TryGet(out this.m_Bloom)&&this.m_BaseBloomThreshold<0f){
                this.m_BaseBloomThreshold=this.m_Bloom.threshold.value;
            }
            // 古い資産（全項目を上書きしていた版）でも、Post Exposure だけの上書きにそろえる
            ConfigureExposureOverride(this.m_Color);
            this.m_Ready=true;
            return true;
        }

        private void OnDestroy(){
            this.m_Ready=false;
        }
    }
}
