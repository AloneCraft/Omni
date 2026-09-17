using TMPro;
using System;
using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>
    /// 画面上のキャプション（タイトル・下部メイン・補足・クレジット）を表示します。
    /// <para>
    /// Screen Space OverlayのCanvasを使うため、対数ワープの影響を一切受けません
    /// （ワールド空間ラベルにするとTMP Radial sidecar系マテリアルの制約を背負い込むうえ、
    /// 動画としては画面固定のキャプションの方が読みやすいためこちらを採ります）。
    /// </para>
    /// 表示内容の正本はショット定義側にあり、このクラスは受け取った文字列と
    /// アルファを反映するだけです（カメラとキャプションの同期ズレを構造的に防ぎます）。
    /// シーン: Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity の "Caption Canvas" に付きます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GalaxyCaptionController:MonoBehaviour{
        [SerializeField]private CanvasGroup m_TitleGroup;
        [SerializeField]private TextMeshProUGUI m_TitleText;
        [SerializeField]private CanvasGroup m_LowerThirdGroup;
        [SerializeField]private TextMeshProUGUI m_CaptionMainText;
        [SerializeField]private TextMeshProUGUI m_CaptionSubText;
        [SerializeField]private CanvasGroup m_LetterboxGroup;

        private string m_AppliedTitleText;
        private string m_AppliedCaptionMainText;
        private string m_AppliedCaptionSubText;
        private bool m_HasAppliedTitleText;
        private bool m_HasAppliedCaptionMainText;
        private bool m_HasAppliedCaptionSubText;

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
            this.m_HasAppliedTitleText=false;
            this.m_HasAppliedCaptionMainText=false;
            this.m_HasAppliedCaptionSubText=false;
        }

        /// <summary>
        /// 指定Showが使用する実際の文字列をTextMeshProへ一度ずつ解析させ、再生中の
        /// Caption切替で内部配列が拡張されない状態を作ります。
        /// </summary>
        /// <remarks>
        /// TextMeshProは長い本文を初めて描画したフレームでTextInfoやMeshInfoを拡張します。
        /// Show開始前に同じ文字列を通すことで、その遅延割り当てをwarm-up前へ移します。
        /// 容量を推測する永続cacheは持たず、Showの正本であるShot配列をライフサイクル境界で
        /// 直接走査します。元の表示文字列は必ず復元します。
        /// </remarks>
        internal void PrewarmForShow(GalaxyShowDefinition show){
            if(show==null||show.Shots==null||show.Shots.Length==0){
                return;
            }

            string originalTitle=this.m_TitleText!=null?this.m_TitleText.text:null;
            string originalMain=this.m_CaptionMainText!=null?this.m_CaptionMainText.text:null;
            string originalSub=this.m_CaptionSubText!=null?this.m_CaptionSubText.text:null;
            try{
                GalaxyShot[] shots=show.Shots;
                for(int index=0;index<shots.Length;index++){
                    GalaxyShot shot=shots[index];
                    PrewarmText(this.m_TitleText,shot.TitleText);
                    PrewarmText(this.m_CaptionMainText,shot.CaptionMain);
                    PrewarmText(this.m_CaptionSubText,shot.CaptionSub);
                }
            }finally{
                RestoreText(this.m_TitleText,originalTitle);
                RestoreText(this.m_CaptionMainText,originalMain);
                RestoreText(this.m_CaptionSubText,originalSub);
            }
        }

        private static void PrewarmText(TextMeshProUGUI text,string value){
            if(text==null){
                return;
            }

            text.text=value??string.Empty;
            text.ForceMeshUpdate(true,true);
        }

        private static void RestoreText(TextMeshProUGUI text,string value){
            if(text==null){
                return;
            }

            text.text=value??string.Empty;
            text.ForceMeshUpdate(true,true);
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

            if(this.m_TitleText!=null&&hasTitle&&
                (!this.m_HasAppliedTitleText||
                 !string.Equals(this.m_AppliedTitleText,shot.TitleText,StringComparison.Ordinal))){
                this.m_TitleText.text=shot.TitleText;
                this.m_AppliedTitleText=shot.TitleText;
                this.m_HasAppliedTitleText=true;
            }

            bool hasCaption=!string.IsNullOrEmpty(shot.CaptionMain)||!string.IsNullOrEmpty(shot.CaptionSub);
            if(this.m_LowerThirdGroup!=null){
                if(hasCaption){
                    this.m_LowerThirdGroup.alpha=alpha;
                }else{
                    this.m_LowerThirdGroup.alpha=0.0f;
                }
            }

            if(this.m_CaptionMainText!=null&&
                (!this.m_HasAppliedCaptionMainText||
                 !string.Equals(this.m_AppliedCaptionMainText,shot.CaptionMain,StringComparison.Ordinal))){
                this.m_CaptionMainText.text=shot.CaptionMain;
                this.m_AppliedCaptionMainText=shot.CaptionMain;
                this.m_HasAppliedCaptionMainText=true;
            }

            if(this.m_CaptionSubText!=null&&
                (!this.m_HasAppliedCaptionSubText||
                 !string.Equals(this.m_AppliedCaptionSubText,shot.CaptionSub,StringComparison.Ordinal))){
                this.m_CaptionSubText.text=shot.CaptionSub;
                this.m_AppliedCaptionSubText=shot.CaptionSub;
                this.m_HasAppliedCaptionSubText=true;
            }

            if(this.m_LetterboxGroup!=null){
                this.m_LetterboxGroup.alpha=1.0f;
            }
        }

        /// <summary>総合GPU検証が実際に提示中の文字列とAlphaを読む内部診断入口です。</summary>
        internal bool TryGetPresentationForDiagnostics(
            out string title,
            out string captionMain,
            out string captionSub,
            out float titleAlpha,
            out float captionAlpha){
            title=this.m_TitleText!=null?this.m_TitleText.text:string.Empty;
            captionMain=this.m_CaptionMainText!=null?this.m_CaptionMainText.text:string.Empty;
            captionSub=this.m_CaptionSubText!=null?this.m_CaptionSubText.text:string.Empty;
            titleAlpha=this.m_TitleGroup!=null?this.m_TitleGroup.alpha:0.0f;
            captionAlpha=this.m_LowerThirdGroup!=null?this.m_LowerThirdGroup.alpha:0.0f;
            return this.m_TitleGroup!=null&&this.m_TitleText!=null&&
                this.m_LowerThirdGroup!=null&&this.m_CaptionMainText!=null&&
                this.m_CaptionSubText!=null&&
                float.IsFinite(titleAlpha)&&float.IsFinite(captionAlpha);
        }
    }
}
