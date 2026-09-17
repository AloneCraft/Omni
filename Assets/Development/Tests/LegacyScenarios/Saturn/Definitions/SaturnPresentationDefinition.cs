using System;
using System.Collections.Generic;
using Omni.Localization;
using Omni.Units;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// Saturn Standard 180秒ショーの通信・字幕・BGM・資産台帳を束ねる演出定義です。
    /// <para>
    /// 軌道や描画パラメータを持つ<c>SaturnShowDefinition</c>とは責務を分け、ここには
    /// プレゼンテーションだけを置きます。両者は同じSequenceTimeを入力に評価されるため、
    /// seekや逆再生でも字幕と立ち絵は常にその時刻へ同期できます。
    /// </para>
    /// Scene: Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity の Saturn Presentation に割り当てます。
    /// </summary>
    [CreateAssetMenu(fileName="SaturnPresentation",menuName="Omni/Saturn/Presentation Definition")]
    public sealed class SaturnPresentationDefinition:ScriptableObject{
        /// <summary>v1 Standardショーの確定尺です。</summary>
        public const double StandardDurationSeconds=180.0;
        private const string StandardDurationSecondsText="180";

        /// <summary>固定採用するPixabay BGMの資産台帳IDです。</summary>
        public const string DefaultBackgroundMusicAssetId="pixabay-space-ambient-cinematic-music-338203";

        /// <summary>固定採用するマイクビープSFXの資産台帳IDです。</summary>
        public const string DefaultMicrophoneBeepAssetId="pixabay-microphone-beep-487083";

        /// <summary>固定採用する警報環境音SFXの資産台帳IDです。</summary>
        public const string DefaultAlarmAmbienceAssetId="pixabay-spaceship-alarm-ambience-192220";

        /// <summary>固定採用するUIビープSFXの資産台帳IDです。</summary>
        public const string DefaultUiBeepsAssetId="pixabay-futuristic-ui-beeps-356129";

        /// <summary>v1のreleaseで必須とする固定SFX資産数です。</summary>
        public const int RequiredSoundEffectAssetCountForRelease=3;

        /// <summary>v1のreleaseで必須とする一意なVOICEVOX生成WAV資産数です。</summary>
        public const int RequiredGeneratedVoiceWavCountForRelease=5;

        [SerializeField]private string m_DisplayName="Saturn Standard 180s";
        [SerializeField]private string m_DurationSeconds=StandardDurationSecondsText;
        [SerializeField]private VoicePresentationProfileAsset m_VoiceProfile;
        [SerializeField]private SaturnAssetManifest m_AssetManifest;
        [SerializeField]private string m_BackgroundMusicAssetId=DefaultBackgroundMusicAssetId;
        [Range(0.0f,1.0f)][SerializeField]private float m_BackgroundMusicVolume=0.7f;
        [SerializeField]private bool m_LoopBackgroundMusic;
        [SerializeField]private string m_BgmSeekToleranceSeconds="0.05";
        [SerializeField]private string[] m_RequiredSoundEffectAssetIds={
            DefaultMicrophoneBeepAssetId,
            DefaultAlarmAmbienceAssetId,
            DefaultUiBeepsAssetId,
        };
        [SerializeField]private SaturnVoiceCue[] m_VoiceCues=Array.Empty<SaturnVoiceCue>();

        /// <summary>Inspectorや通信UIに表示するショー名です。</summary>
        public string DisplayName{
            get{
                return this.m_DisplayName;
            }
        }

        /// <summary>ショーの確定尺です。v1では180秒でなければrelease validationに失敗します。</summary>
        public double DurationSeconds{
            get{
                return this.Duration.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>ショーの確定尺を表す固定精度値です。</summary>
        public Duration Duration{
            get{
                return Duration.TryFromSeconds(this.m_DurationSeconds,out Duration value)
                    ?value
                    :Duration.Zero;
            }
        }

        /// <summary>通信役の差し替え可能なプロフィールです。</summary>
        public VoicePresentationProfileAsset VoiceProfile{
            get{
                return this.m_VoiceProfile;
            }
        }

        /// <summary>音声・画像・規約証跡の唯一の台帳です。</summary>
        public SaturnAssetManifest AssetManifest{
            get{
                return this.m_AssetManifest;
            }
        }

        /// <summary>SequenceTimeへ同期するBGMの資産台帳IDです。</summary>
        public string BackgroundMusicAssetId{
            get{
                return this.m_BackgroundMusicAssetId;
            }
        }

        /// <summary>BGMの基準音量(0〜1)です。</summary>
        public float BackgroundMusicVolume{
            get{
                return this.m_BackgroundMusicVolume;
            }
        }

        /// <summary>BGMを尺の終端でループするならtrueです。</summary>
        public bool LoopBackgroundMusic{
            get{
                return this.m_LoopBackgroundMusic;
            }
        }

        /// <summary>seek後に許容するBGMとSequenceTimeの最大ずれ秒数です。</summary>
        public double BgmSeekToleranceSeconds{
            get{
                return this.BgmSeekTolerance.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>seek後に許容するBGMずれの固定精度値です。</summary>
        public Duration BgmSeekTolerance{
            get{
                return Duration.TryFromSeconds(this.m_BgmSeekToleranceSeconds,out Duration value)
                    ?value
                    :Duration.Zero;
            }
        }

        /// <summary>必須SFX台帳IDの数です。</summary>
        public int RequiredSoundEffectAssetCount{
            get{
                return this.m_RequiredSoundEffectAssetIds==null?0:this.m_RequiredSoundEffectAssetIds.Length;
            }
        }

        /// <summary>通信台本キュー数です。</summary>
        public int VoiceCueCount{
            get{
                return this.m_VoiceCues==null?0:this.m_VoiceCues.Length;
            }
        }

        /// <summary>指定インデックスの通信台本キューを取得します。</summary>
        /// <param name="index">取得する台本キューの索引。</param>
        /// <param name="cue">取得した通信台本キュー。</param>
        /// <returns>範囲内ならtrueです。</returns>
        public bool TryGetVoiceCue(int index,out SaturnVoiceCue cue){
            cue=default;
            if(this.m_VoiceCues==null||index<0||index>=this.m_VoiceCues.Length){
                return false;
            }

            cue=this.m_VoiceCues[index];
            return true;
        }

        /// <summary>指定インデックスの必須SFX台帳IDを取得します。</summary>
        /// <param name="index">取得するSFX索引。</param>
        /// <param name="assetId">取得した台帳ID。</param>
        /// <returns>範囲内ならtrueです。</returns>
        public bool TryGetRequiredSoundEffectAssetId(int index,out string assetId){
            assetId="";
            if(this.m_RequiredSoundEffectAssetIds==null||index<0||index>=this.m_RequiredSoundEffectAssetIds.Length){
                return false;
            }

            assetId=this.m_RequiredSoundEffectAssetIds[index];
            return !string.IsNullOrWhiteSpace(assetId);
        }

        /// <summary>資産台帳からBGMを取得します。</summary>
        /// <param name="clip">解決したBGMクリップ。</param>
        /// <returns>BGMとして解決できた場合はtrueです。</returns>
        public bool TryResolveBackgroundMusic(out AudioClip clip){
            clip=null;
            if(this.m_AssetManifest==null||!this.m_AssetManifest.TryGetEntry(this.m_BackgroundMusicAssetId,out SaturnAssetManifestEntry entry)||entry.Kind!=SaturnAssetKind.BackgroundMusic){
                return false;
            }

            clip=entry.Asset as AudioClip;
            return clip!=null;
        }

        /// <summary>
        /// Presentation Builderが演出定義をまとめて差し替えるための設定入口です。
        /// </summary>
        /// <param name="displayName">UIに表示するショー名。</param>
        /// <param name="voiceProfile">通信役プロフィール。</param>
        /// <param name="assetManifest">資産台帳。</param>
        /// <param name="backgroundMusicAssetId">BGMの台帳ID。</param>
        /// <param name="voiceCues">時系列順の通信台本。</param>
        public void Configure(string displayName,VoicePresentationProfileAsset voiceProfile,SaturnAssetManifest assetManifest,string backgroundMusicAssetId,SaturnVoiceCue[] voiceCues){
            this.m_DisplayName=displayName;
            this.m_VoiceProfile=voiceProfile;
            this.m_AssetManifest=assetManifest;
            this.m_BackgroundMusicAssetId=backgroundMusicAssetId;
            this.m_VoiceCues=voiceCues??Array.Empty<SaturnVoiceCue>();
        }

        /// <summary>
        /// 実行ファイルを作る前に、必須WAV・BGM・立ち絵・Credits・台本を検証します。
        /// </summary>
        /// <param name="issues">検出した問題を追記する先。</param>
        /// <returns>リリースを止める問題がなければtrueです。</returns>
        public bool ValidateForRelease(List<SaturnAssetValidationIssue> issues){
            if(issues==null){
                throw new ArgumentNullException(nameof(issues));
            }

            int issueStart=issues.Count;
            Duration.TryFromSeconds(StandardDurationSecondsText,out Duration standardDuration);
            if(this.Duration!=standardDuration){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,"presentation-duration",OmniL10n.Tr("v1 releases only the Standard 180-second show.")));
            }

            if(this.m_AssetManifest==null){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.ManifestMissing,"presentation",OmniL10n.Tr("The Saturn asset manifest is not set.")));
            }else{
                this.m_AssetManifest.ValidateForRelease(issues);
                this.ValidateRequiredAsset(this.m_BackgroundMusicAssetId,SaturnAssetKind.BackgroundMusic,"BGM",issues);
                this.ValidateRequiredSoundEffects(issues);
            }

            if(this.m_VoiceProfile==null){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,"voice-profile",OmniL10n.Tr("The communication voice profile is not set.")));
            }else{
                this.m_VoiceProfile.ValidateForRelease(this.m_AssetManifest,issues);
            }

            this.ValidateVoiceCues(issues);
            return !HasBlockingIssue(issues,issueStart);
        }

        private void ValidateRequiredSoundEffects(List<SaturnAssetValidationIssue> issues){
            if(this.m_RequiredSoundEffectAssetIds==null){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetCountMismatch,"sfx",OmniL10n.Tr("The v1 release requires manifest IDs for all 3 fixed SFX.")));
                return;
            }

            if(this.m_RequiredSoundEffectAssetIds.Length!=RequiredSoundEffectAssetCountForRelease){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetCountMismatch,"sfx",OmniL10n.Tr("The v1 release requires manifest IDs for all 3 fixed SFX.")));
            }

            var assetIds=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<this.m_RequiredSoundEffectAssetIds.Length;i++){
                string assetId=this.m_RequiredSoundEffectAssetIds[i];
                if(string.IsNullOrWhiteSpace(assetId)||!assetIds.Add(assetId)){
                    issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetCountMismatch,"sfx",OmniL10n.Tr("The v1 release's 3 fixed SFX manifest IDs must all be unique.")));
                }

                this.ValidateRequiredAsset(assetId,SaturnAssetKind.SoundEffect,"SFX",issues);
            }
        }

        private void ValidateRequiredAsset(string assetId,SaturnAssetKind expectedKind,string label,List<SaturnAssetValidationIssue> issues){
            if(string.IsNullOrWhiteSpace(assetId)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetIdUnresolved,label,OmniL10n.Tr("The required {0}'s manifest ID is empty.",label)));
                return;
            }

            if(!this.m_AssetManifest.TryGetEntry(assetId,out SaturnAssetManifestEntry entry)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetIdUnresolved,assetId,OmniL10n.Tr("The required {0} could not be resolved from the manifest.",label)));
                return;
            }

            if(entry.Kind!=expectedKind){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.AssetKindMismatch,assetId,OmniL10n.Tr("The required {0}'s asset kind is not {1}.",label,expectedKind)));
            }

            if(!entry.RequiredForRelease){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.ReleaseRequiredFlagMissing,assetId,OmniL10n.Tr("Add the required {0} to the manifest as a release-required asset.",label)));
            }
            if(!(entry.Asset is AudioClip)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,assetId,OmniL10n.Tr("The required {0}'s AudioClip reference is missing.",label)));
            }
        }

        private void ValidateVoiceCues(List<SaturnAssetValidationIssue> issues){
            if(this.m_VoiceCues==null||this.m_VoiceCues.Length==0){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,"voice-cues",OmniL10n.Tr("There are no communication script cues.")));
                return;
            }

            if(this.m_VoiceCues.Length!=RequiredGeneratedVoiceWavCountForRelease){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetCountMismatch,"voice-wavs",OmniL10n.Tr("The v1 release requires 5 unique VOICEVOX-generated WAVs.")));
            }

            var cueIds=new HashSet<string>(StringComparer.Ordinal);
            var generatedWavAssetIds=new HashSet<string>(StringComparer.Ordinal);
            Duration presentationDuration=this.Duration;
            Duration previousStart=Duration.Zero;
            bool hasPreviousStart=false;
            for(int i=0;i<this.m_VoiceCues.Length;i++){
                SaturnVoiceCue cue=this.m_VoiceCues[i];
                VoicePresentationLineResolver.Resolve(this.m_VoiceProfile,in cue,out string generatedWavAssetId,out string subtitle,out _,out _);
                if(!string.IsNullOrWhiteSpace(generatedWavAssetId)){
                    generatedWavAssetIds.Add(generatedWavAssetId);
                }

                if(string.IsNullOrWhiteSpace(cue.CueId)||!cueIds.Add(cue.CueId)||string.IsNullOrWhiteSpace(subtitle)||string.IsNullOrWhiteSpace(generatedWavAssetId)){
                    issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,$"voice-cue-{i}",OmniL10n.Tr("Set the communication script cue's ID, caption, and WAV manifest ID, and do not duplicate the ID.")));
                }

                Duration cueStart=cue.StartSequenceTime;
                Duration cueDuration=cue.DisplayDuration;
                if(cueStart<Duration.Zero||
                    cueDuration<=Duration.Zero||
                    !Duration.TryAdd(cueStart,cueDuration,out Duration cueEnd)||
                    cueEnd>presentationDuration||
                    (hasPreviousStart&&cueStart<previousStart)){
                    issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,cue.CueId,OmniL10n.Tr("The communication script cue's time is out of range or not in chronological order.")));
                }

                previousStart=cueStart;
                hasPreviousStart=true;
                if(this.m_AssetManifest==null||!this.m_AssetManifest.TryGetEntry(generatedWavAssetId,out SaturnAssetManifestEntry entry)){
                    issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetIdUnresolved,generatedWavAssetId,OmniL10n.Tr("The communication cue's generated WAV could not be resolved from the manifest.")));
                }else{
                    if(entry.Kind!=SaturnAssetKind.GeneratedVoiceWav||!(entry.Asset is AudioClip)){
                        issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.AssetKindMismatch,generatedWavAssetId,OmniL10n.Tr("A communication cue can only reference a GeneratedVoiceWav AudioClip.")));
                    }

                    if(!entry.RequiredForRelease){
                        issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.ReleaseRequiredFlagMissing,generatedWavAssetId,OmniL10n.Tr("Add the communication cue's generated WAV to the manifest as a release-required asset.")));
                    }
                }
            }

            if(generatedWavAssetIds.Count!=RequiredGeneratedVoiceWavCountForRelease){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetCountMismatch,"voice-wavs",OmniL10n.Tr("The v1 release requires 5 unique VOICEVOX-generated WAVs.")));
            }
        }

        private static bool HasBlockingIssue(List<SaturnAssetValidationIssue> issues,int startIndex){
            for(int i=startIndex;i<issues.Count;i++){
                if(issues[i].IsBlocking){
                    return true;
                }
            }

            return false;
        }

    }
}
