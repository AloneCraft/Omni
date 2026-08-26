using TMPro;
using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>
    /// 画面上のキャプション（タイトル・下部メイン・補足・クレジット）を表示します。
    /// <para>
    /// Screen Space OverlayのCanvasを使うため、対数ワープの影響を一切受けません
    /// （ワールド空間ラベルにするとRadialTMPSDF系マテリアルの制約を背負い込むうえ、
    /// 動画としては画面固定のキャプションの方が読みやすいためこちらを採ります）。
    /// </para>
    /// 表示内容の正本はショット定義側にあり、このクラスは受け取った文字列と
    /// アルファを反映するだけです（カメラとキャプションの同期ズレを構造的に防ぎます）。
    /// シーン: Assets/Scenes/Galaxy/Galaxy.unity の "Caption Canvas" に付きます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GalaxyCaptionController:MonoBehaviour{
        [SerializeField]private CanvasGroup m_TitleGroup;
        [SerializeField]private TextMeshProUGUI m_TitleText;
        [SerializeField]private CanvasGroup m_LowerThirdGroup;
        [SerializeField]private TextMeshProUGUI m_CaptionMainText;
        [SerializeField]private TextMeshProUGUI m_CaptionSubText;
        [SerializeField]private CanvasGroup m_LetterboxGroup;

        /// <summary>
        /// シーン生成時に依存を配線します。GalaxySceneBuilderから呼びます。
        /// </summary>
        /// <param name="titleGroup">中央タイトルのフェード制御。</param>
        /// <param name="titleText">中央タイトルの本文。</param>
        /// <param name="lowerThirdGroup">下部キャプションのフェード制御。</param>
        /// <param name="captionMain">下部メインキャプションの本文。</param>
        /// <param name="captionSub">下部補足キャプションの本文。</param>
        /// <param name="letterboxGroup">シネマスコープ黒帯のフェード制御。</param>
        public void Configure(CanvasGroup titleGroup,TextMeshProUGUI titleText,CanvasGroup lowerThirdGroup,TextMeshProUGUI captionMain,TextMeshProUGUI captionSub,CanvasGroup letterboxGroup){
            this.m_TitleGroup=titleGroup;
            this.m_TitleText=titleText;
            this.m_LowerThirdGroup=lowerThirdGroup;
            this.m_CaptionMainText=captionMain;
            this.m_CaptionSubText=captionSub;
            this.m_LetterboxGroup=letterboxGroup;
        }

        /// <summary>
        /// ショットのキャプション内容を反映します。
        /// </summary>
        /// <param name="shot">現在のショット。</param>
        /// <param name="alpha">フェード係数(0〜1)。0なら見えません。</param>
        public void Apply(in GalaxyShot shot,float alpha){
            bool hasTitle=!string.IsNullOrEmpty(shot.TitleText);
            if(this.m_TitleGroup!=null){
                if(hasTitle){
                    this.m_TitleGroup.alpha=alpha;
                }else{
                    this.m_TitleGroup.alpha=0.0f;
                }
            }

            if(this.m_TitleText!=null&&hasTitle){
                this.m_TitleText.text=shot.TitleText;
            }

            bool hasCaption=!string.IsNullOrEmpty(shot.CaptionMain)||!string.IsNullOrEmpty(shot.CaptionSub);
            if(this.m_LowerThirdGroup!=null){
                if(hasCaption){
                    this.m_LowerThirdGroup.alpha=alpha;
                }else{
                    this.m_LowerThirdGroup.alpha=0.0f;
                }
            }

            if(this.m_CaptionMainText!=null){
                this.m_CaptionMainText.text=shot.CaptionMain;
            }

            if(this.m_CaptionSubText!=null){
                this.m_CaptionSubText.text=shot.CaptionSub;
            }

            if(this.m_LetterboxGroup!=null){
                this.m_LetterboxGroup.alpha=1.0f;
            }
        }
    }
}
