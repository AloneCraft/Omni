using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Omni.Saturn{
    /// <summary>
    /// Saturn通信の字幕、話者名、立ち絵、Credits表示をCanvasへ反映します。
    /// <para>
    /// 表示内容の正本は<see cref="SaturnPresentationDefinition"/>であり、このクラスは
    /// <see cref="SaturnPresentationFrame"/>を反映するだけです。Scene: Saturnシーンの
    /// "Saturn Presentation Canvas"に付与します。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SaturnCaptionController:MonoBehaviour{
        [SerializeField]private CanvasGroup m_SubtitleGroup;
        [SerializeField]private TextMeshProUGUI m_SpeakerText;
        [SerializeField]private TextMeshProUGUI m_SubtitleText;
        [SerializeField]private CanvasGroup m_PortraitGroup;
        [SerializeField]private Image m_PortraitImage;
        [SerializeField]private TextMeshProUGUI m_CreditText;

        private VoicePresentationProfileAsset m_AppliedProfile;
        private SaturnAssetManifest m_AppliedManifest;

        /// <summary>Scene BuilderがCanvas参照を配線します。</summary>
        /// <param name="subtitleGroup">字幕全体のフェード制御。</param>
        /// <param name="speakerText">話者名テキスト。</param>
        /// <param name="subtitleText">字幕本文テキスト。</param>
        /// <param name="portraitGroup">立ち絵全体のフェード制御。</param>
        /// <param name="portraitImage">立ち絵Image。</param>
        /// <param name="creditText">Creditsテキスト。</param>
        public void Configure(CanvasGroup subtitleGroup,TextMeshProUGUI speakerText,TextMeshProUGUI subtitleText,CanvasGroup portraitGroup,Image portraitImage,TextMeshProUGUI creditText){
            this.m_SubtitleGroup=subtitleGroup;
            this.m_SpeakerText=speakerText;
            this.m_SubtitleText=subtitleText;
            this.m_PortraitGroup=portraitGroup;
            this.m_PortraitImage=portraitImage;
            this.m_CreditText=creditText;
        }

        /// <summary>プロフィール変更時に立ち絵とCreditsを更新します。</summary>
        /// <param name="profile">通信役プロフィール。</param>
        /// <param name="manifest">立ち絵を解決する資産台帳。</param>
        public void ApplyProfile(VoicePresentationProfileAsset profile,SaturnAssetManifest manifest){
            if(this.m_AppliedProfile==profile&&this.m_AppliedManifest==manifest){
                return;
            }

            this.m_AppliedProfile=profile;
            this.m_AppliedManifest=manifest;
            if(this.m_PortraitImage!=null){
                Sprite portrait=null;
                if(profile!=null){
                    profile.TryResolvePortrait(manifest,out portrait);
                }

                this.m_PortraitImage.sprite=portrait;
                this.m_PortraitImage.enabled=portrait!=null;
            }

            if(this.m_CreditText!=null){
                this.m_CreditText.text=profile==null?"":profile.RequiredCreditLine;
            }
        }

        /// <summary>指定時刻の通信UI状態をCanvasへ反映します。</summary>
        /// <param name="frame">純粋評価済みの通信UI状態。</param>
        public void Apply(in SaturnPresentationFrame frame){
            if(this.m_SubtitleGroup!=null){
                this.m_SubtitleGroup.alpha=frame.SubtitleAlpha;
            }

            if(this.m_SpeakerText!=null){
                this.m_SpeakerText.text=frame.SpeakerName;
            }

            if(this.m_SubtitleText!=null){
                this.m_SubtitleText.text=frame.Subtitle;
            }

            bool canShowPortrait=frame.ShowPortrait&&frame.HasActiveVoiceCue&&this.m_PortraitImage!=null&&this.m_PortraitImage.sprite!=null;
            if(this.m_PortraitGroup!=null){
                this.m_PortraitGroup.alpha=canShowPortrait?frame.SubtitleAlpha:0.0f;
            }

            if(this.m_PortraitImage!=null){
                this.m_PortraitImage.enabled=canShowPortrait;
            }
        }
    }
}
