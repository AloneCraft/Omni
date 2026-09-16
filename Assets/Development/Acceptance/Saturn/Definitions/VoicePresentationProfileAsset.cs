using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// 通信役の話者・立ち絵・クレジットを一括して差し替えるプロフィールです。
    /// <para>
    /// v1の既定はVOICEVOX:九州そら（ノーマル）ですが、台本や再生制御はこの型の
    /// 話者固有の値へ依存しません。音源そのものは<see cref="SaturnAssetManifest"/>に
    /// 登録した事前生成WAVだけを使い、VOICEVOX Engine・model・ネットワーク処理は保持しません。
    /// </para>
    /// Scene: SaturnシーンのPresentation Definitionから参照します。
    /// </summary>
    [CreateAssetMenu(fileName="VoicePresentationProfile",menuName="Omni/Saturn/Voice Presentation Profile")]
    public sealed class VoicePresentationProfileAsset:ScriptableObject{
        [SerializeField]private string m_ProfileId="voicevox-kyushu-sora-normal";
        [SerializeField]private string m_DisplayName="VOICEVOX:九州そら";
        [SerializeField]private string m_SpeakerName="九州そら";
        [SerializeField]private string m_StyleName="ノーマル";
        [SerializeField]private int m_StyleId=-1;
        [SerializeField]private string m_VoicevoxVersion="";
        [SerializeField]private string m_PortraitAssetId="";
        [TextArea(2,6)][SerializeField]private string m_RequiredCreditLine="VOICEVOX:九州そら";
        [SerializeField]private string m_VoicevoxTermsUrl="https://voicevox.hiroshiba.jp/term/";
        [SerializeField]private string m_VoiceSourceTermsUrl="https://zunko.jp/con_ongen_kiyaku.html";
        [SerializeField]private string m_CharacterGuidelineUrl="https://zunko.jp/guideline.html";
        [SerializeField]private VoicePresentationLine[] m_VoiceLines=Array.Empty<VoicePresentationLine>();

        /// <summary>台帳・台本から参照するプロフィールIDです。</summary>
        public string ProfileId{
            get{
                return this.m_ProfileId;
            }
        }

        /// <summary>UIとCreditsに出す話者表示名です。</summary>
        public string DisplayName{
            get{
                return this.m_DisplayName;
            }
        }

        /// <summary>音声キャラクター名です。</summary>
        public string SpeakerName{
            get{
                return this.m_SpeakerName;
            }
        }

        /// <summary>使用する話者スタイル名です。</summary>
        public string StyleName{
            get{
                return this.m_StyleName;
            }
        }

        /// <summary>生成時に確定したVOICEVOX style IDです。</summary>
        public int StyleId{
            get{
                return this.m_StyleId;
            }
        }

        /// <summary>WAV生成に使用したVOICEVOX版です。</summary>
        public string VoicevoxVersion{
            get{
                return this.m_VoicevoxVersion;
            }
        }

        /// <summary>立ち絵を指す資産台帳IDです。</summary>
        public string PortraitAssetId{
            get{
                return this.m_PortraitAssetId;
            }
        }

        /// <summary>最低限Creditsへ表示する帰属文です。</summary>
        public string RequiredCreditLine{
            get{
                return this.m_RequiredCreditLine;
            }
        }

        /// <summary>VOICEVOX利用規約URLです。</summary>
        public string VoicevoxTermsUrl{
            get{
                return this.m_VoicevoxTermsUrl;
            }
        }

        /// <summary>音源利用規約URLです。</summary>
        public string VoiceSourceTermsUrl{
            get{
                return this.m_VoiceSourceTermsUrl;
            }
        }

        /// <summary>キャラクターガイドラインURLです。</summary>
        public string CharacterGuidelineUrl{
            get{
                return this.m_CharacterGuidelineUrl;
            }
        }
        /// <summary>このプロフィールが上書きする通信行数です。</summary>
        public int VoiceLineCount{
            get{
                return this.m_VoiceLines==null?0:this.m_VoiceLines.Length;
            }
        }

        /// <summary>台本キューIDから、話者固有のWAV・字幕・立ち絵設定を取得します。</summary>
        /// <param name="cueId">解決する台本キューID。</param>
        /// <param name="line">解決した話者固有の通信行。</param>
        /// <returns>プロフィール側の上書き行がある場合はtrueです。</returns>
        public bool TryGetVoiceLine(string cueId,out VoicePresentationLine line){
            line=null;
            if(string.IsNullOrWhiteSpace(cueId)||this.m_VoiceLines==null){
                return false;
            }

            for(int i=0;i<this.m_VoiceLines.Length;i++){
                VoicePresentationLine candidate=this.m_VoiceLines[i];
                if(candidate!=null&&string.Equals(candidate.CueId,cueId,StringComparison.Ordinal)){
                    line=candidate;
                    return true;
                }
            }

            return false;
        }


        /// <summary>台帳から通信時に表示する立ち絵を解決します。</summary>
        /// <param name="manifest">資産の唯一の台帳。</param>
        /// <param name="portrait">解決した立ち絵Sprite。</param>
        /// <returns>Spriteを解決できた場合はtrueです。</returns>
        public bool TryResolvePortrait(SaturnAssetManifest manifest,out Sprite portrait){
            portrait=null;
            if(manifest==null||string.IsNullOrWhiteSpace(this.m_PortraitAssetId)){
                return false;
            }

            return manifest.TryGetSprite(this.m_PortraitAssetId,out portrait);
        }

        /// <summary>話者プロフィールに必要な権利情報と立ち絵参照を検証します。</summary>
        /// <param name="manifest">立ち絵を引く資産台帳。</param>
        /// <param name="issues">検出した問題を追記する先。</param>
        /// <returns>リリースを止める問題がなければtrueです。</returns>
        public bool ValidateForRelease(SaturnAssetManifest manifest,List<SaturnAssetValidationIssue> issues){
            if(issues==null){
                throw new ArgumentNullException(nameof(issues));
            }

            int issueStart=issues.Count;
            if(string.IsNullOrWhiteSpace(this.m_ProfileId)||string.IsNullOrWhiteSpace(this.m_DisplayName)||
                string.IsNullOrWhiteSpace(this.m_SpeakerName)||string.IsNullOrWhiteSpace(this.m_StyleName)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,this.m_ProfileId,OmniL10n.Tr("Set the communication voice profile's ID, display name, speaker name, and style name.")));
            }

            if(this.m_StyleId<0){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.VoiceProfileStyleIdMissing,this.m_ProfileId,OmniL10n.Tr("Set a finalized VOICEVOX style ID.")));
            }

            if(string.IsNullOrWhiteSpace(this.m_VoicevoxVersion)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.VoiceProfileVersionMissing,this.m_ProfileId,OmniL10n.Tr("Set the VOICEVOX version used to generate the WAV.")));
            }

            if(string.IsNullOrWhiteSpace(this.m_RequiredCreditLine)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.AttributionMissing,this.m_ProfileId,OmniL10n.Tr("The communication voice's Credits attribution text is missing.")));
            }

            if(string.IsNullOrWhiteSpace(this.m_VoicevoxTermsUrl)||string.IsNullOrWhiteSpace(this.m_VoiceSourceTermsUrl)||string.IsNullOrWhiteSpace(this.m_CharacterGuidelineUrl)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.TermsUrlMissing,this.m_ProfileId,OmniL10n.Tr("Record the terms URLs for VOICEVOX, the voice source, and the character.")));
            }

            if(string.IsNullOrWhiteSpace(this.m_PortraitAssetId)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.PortraitAssetIdMissing,this.m_ProfileId,OmniL10n.Tr("The communication portrait's manifest ID is missing.")));
            }else if(manifest==null){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,this.m_PortraitAssetId,OmniL10n.Tr("There is no manifest to validate the communication portrait against.")));
            }else if(!manifest.TryGetEntry(this.m_PortraitAssetId,out SaturnAssetManifestEntry entry)||entry.Kind!=SaturnAssetKind.Portrait||!(entry.Asset is Sprite)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,this.m_PortraitAssetId,OmniL10n.Tr("Register the communication portrait in the manifest as a Portrait Sprite.")));
            }else if(!entry.RequiredForRelease){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.ReleaseRequiredFlagMissing,this.m_PortraitAssetId,OmniL10n.Tr("Add the communication portrait to the manifest as a release-required asset.")));
            }
            if(this.m_VoiceLines!=null){
                var cueIds=new HashSet<string>(StringComparer.Ordinal);
                for(int i=0;i<this.m_VoiceLines.Length;i++){
                    VoicePresentationLine line=this.m_VoiceLines[i];
                    if(line==null||string.IsNullOrWhiteSpace(line.CueId)||!cueIds.Add(line.CueId)||string.IsNullOrWhiteSpace(line.GeneratedWavAssetId)||string.IsNullOrWhiteSpace(line.Subtitle)){
                        issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,this.m_ProfileId,OmniL10n.Tr("Each communication line in the speaker profile needs a unique cue ID, generated WAV manifest ID, and caption.")));
                    }
                }
            }

            for(int i=issueStart;i<issues.Count;i++){
                if(issues[i].IsBlocking){
                    return false;
                }
            }

            return true;
        }
    }
}
