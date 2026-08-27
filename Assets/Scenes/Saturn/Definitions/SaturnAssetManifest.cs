using System;
using System.Collections.Generic;
using Omni.Localization;
using UnityEngine;

namespace Omni.Saturn{
    /// <summary>
    /// Saturnデモで使う配布物の分類です。
    /// <para>
    /// VOICEVOX Engineや音声モデルはこの列挙に含めません。Playerへ入れるのは、
    /// 事前に生成して権利情報を記録したWAVだけ、という配布境界を型で表します。
    /// </para>
    /// </summary>
    public enum SaturnAssetKind{
        /// <summary>VOICEVOXで事前生成した通信音声WAVです。</summary>
        GeneratedVoiceWav=0,

        /// <summary>ショー全体に同期するBGMです。</summary>
        BackgroundMusic=1,

        /// <summary>通信やUIに使う効果音です。</summary>
        SoundEffect=2,

        /// <summary>通信中に表示する立ち絵です。</summary>
        Portrait=3,

        /// <summary>配布元の利用規約を固定したスナップショットです。</summary>
        LicenseSnapshot=4,

        /// <summary>取得元・取得日時を裏付けるダウンロード証跡です。</summary>
        DownloadEvidence=5,
    }

    /// <summary>リリース資産検証で検出する重要度です。</summary>
    public enum SaturnAssetValidationSeverity{
        /// <summary>リリースを止める不備です。</summary>
        Error=0,

        /// <summary>リリースは止めないものの、確認が必要な不備です。</summary>
        Warning=1,
    }

    /// <summary>資産台帳の検証失敗を機械判定できる分類です。</summary>
    public enum SaturnAssetValidationCode{
        /// <summary>台帳そのものが未設定または空です。</summary>
        ManifestMissing=0,

        /// <summary>資産台帳IDが空です。</summary>
        AssetIdMissing=1,

        /// <summary>資産台帳IDが重複しています。</summary>
        AssetIdDuplicated=2,

        /// <summary>必須資産のUnity参照が未設定です。</summary>
        RequiredAssetMissing=3,

        /// <summary>必須資産の取得元URLがありません。</summary>
        SourceUrlMissing=4,

        /// <summary>必須資産の利用規約URLがありません。</summary>
        TermsUrlMissing=5,

        /// <summary>必須資産の取得日がありません。</summary>
        RetrievedOnMissing=6,

        /// <summary>生成物に必要な生成日がありません。</summary>
        GeneratedOnMissing=7,

        /// <summary>SHA-256が空または書式不正です。</summary>
        ContentHashInvalid=8,

        /// <summary>要求された台帳IDが存在しません。</summary>
        RequiredAssetIdUnresolved=9,

        /// <summary>台帳IDは存在するものの、期待する種類と一致しません。</summary>
        AssetKindMismatch=10,

        /// <summary>必要なクレジット文がありません。</summary>
        AttributionMissing=11,

        /// <summary>必須コンテンツがrelease必須資産として台帳化されていません。</summary>
        ReleaseRequiredFlagMissing=12,

        /// <summary>規約またはダウンロード証跡TextAssetが空、または開発用の未確定記録です。</summary>
        EvidenceTextInvalid=13,

        /// <summary>v1で固定する必須資産数と一致しません。</summary>
        RequiredAssetCountMismatch=14,

        /// <summary>VOICEVOX話者プロフィールのstyle IDが未確定です。</summary>
        VoiceProfileStyleIdMissing=15,

        /// <summary>VOICEVOX話者プロフィールの生成版が未記録です。</summary>
        VoiceProfileVersionMissing=16,

        /// <summary>VOICEVOX話者プロフィールの立ち絵台帳IDが未設定です。</summary>
        PortraitAssetIdMissing=17,
    }

    /// <summary>資産台帳の検証結果1件です。</summary>
    public readonly struct SaturnAssetValidationIssue{
        /// <summary>問題の重要度です。</summary>
        public SaturnAssetValidationSeverity Severity{get;}

        /// <summary>問題を機械判定するコードです。</summary>
        public SaturnAssetValidationCode Code{get;}

        /// <summary>問題の対象となる資産台帳IDです。</summary>
        public string AssetId{get;}

        /// <summary>人間が読める問題の説明です。</summary>
        public string Message{get;}

        /// <summary>リリースを停止すべき問題ならtrueです。</summary>
        public bool IsBlocking{
            get{
                return this.Severity==SaturnAssetValidationSeverity.Error;
            }
        }

        /// <summary>検証結果を作ります。</summary>
        /// <param name="severity">問題の重要度。</param>
        /// <param name="code">問題の機械判定コード。</param>
        /// <param name="assetId">対象の台帳ID。</param>
        /// <param name="message">人間が読む説明。</param>
        public SaturnAssetValidationIssue(SaturnAssetValidationSeverity severity,SaturnAssetValidationCode code,string assetId,string message){
            this.Severity=severity;
            this.Code=code;
            this.AssetId=assetId;
            this.Message=message;
        }

        /// <inheritdoc/>
        public override string ToString(){
            return $"[{this.Severity}] {this.Code} ({this.AssetId}): {this.Message}";
        }
    }

    /// <summary>
    /// 1つの配布資産と、その出典・規約・検証用hashを結び付ける台帳行です。
    /// </summary>
    [Serializable]
    public sealed class SaturnAssetManifestEntry{
        [SerializeField]private string m_AssetId="";
        [SerializeField]private SaturnAssetKind m_Kind=SaturnAssetKind.GeneratedVoiceWav;
        [SerializeField]private UnityEngine.Object m_Asset;
        [SerializeField]private bool m_RequiredForRelease=true;
        [SerializeField]private string m_SourceUrl="";
        [SerializeField]private string m_TermsUrl="";
        [SerializeField]private string m_RetrievedOnUtc="";
        [SerializeField]private string m_GeneratedOnUtc="";
        [SerializeField]private string m_ContentHashSha256="";
        [TextArea(2,6)][SerializeField]private string m_Attribution="";

        /// <summary>他の定義が参照する安定した台帳IDです。</summary>
        public string AssetId{
            get{
                return this.m_AssetId;
            }
        }

        /// <summary>資産の用途分類です。</summary>
        public SaturnAssetKind Kind{
            get{
                return this.m_Kind;
            }
        }

        /// <summary>Playerに実際に含めるUnity資産です。</summary>
        public UnityEngine.Object Asset{
            get{
                return this.m_Asset;
            }
        }

        /// <summary>この資産が欠けるとrelease validationを失敗させるならtrueです。</summary>
        public bool RequiredForRelease{
            get{
                return this.m_RequiredForRelease;
            }
        }

        /// <summary>取得元ページまたは生成元を示すURLです。</summary>
        public string SourceUrl{
            get{
                return this.m_SourceUrl;
            }
        }

        /// <summary>適用される利用規約を示すURLです。</summary>
        public string TermsUrl{
            get{
                return this.m_TermsUrl;
            }
        }

        /// <summary>素材を取得したUTC日時です。</summary>
        public string RetrievedOnUtc{
            get{
                return this.m_RetrievedOnUtc;
            }
        }

        /// <summary>WAVなどを生成したUTC日時です。外部素材では空にできます。</summary>
        public string GeneratedOnUtc{
            get{
                return this.m_GeneratedOnUtc;
            }
        }

        /// <summary>Playerへ入れるファイルのSHA-256です。</summary>
        public string ContentHashSha256{
            get{
                return this.m_ContentHashSha256;
            }
        }

        /// <summary>Creditsに表示する帰属文です。</summary>
        public string Attribution{
            get{
                return this.m_Attribution;
            }
        }

        /// <summary>
        /// Saturn Scene Builderとテストが、1行分の台帳情報をまとめて設定します。
        /// 実行時ネットワーク取得は行わず、<paramref name="asset"/>にはPlayerに組み込む既存資産だけを渡します。
        /// </summary>
        /// <param name="assetId">他の定義から参照する安定した台帳ID。空文字はrelease validationで失敗します。</param>
        /// <param name="kind">資産の用途分類。</param>
        /// <param name="asset">Playerに組み込むUnity資産。nullは欠損検証用に使えます。</param>
        /// <param name="requiredForRelease">releaseに必須ならtrue。</param>
        /// <param name="sourceUrl">取得元URL。空文字はrelease validationで失敗します。</param>
        /// <param name="termsUrl">利用規約URL。空文字はrelease validationで失敗します。</param>
        /// <param name="retrievedOnUtc">取得UTC日時。空文字はrelease validationで失敗します。</param>
        /// <param name="generatedOnUtc">生成UTC日時。生成WAVでは必須です。</param>
        /// <param name="contentHashSha256">配布物のSHA-256。空文字はrelease validationで失敗します。</param>
        /// <param name="attribution">Creditsに表示する帰属文。空文字はrelease validationで失敗します。</param>
        public void Configure(
            string assetId,
            SaturnAssetKind kind,
            UnityEngine.Object asset,
            bool requiredForRelease,
            string sourceUrl,
            string termsUrl,
            string retrievedOnUtc,
            string generatedOnUtc,
            string contentHashSha256,
            string attribution){
            this.m_AssetId=assetId??string.Empty;
            this.m_Kind=kind;
            this.m_Asset=asset;
            this.m_RequiredForRelease=requiredForRelease;
            this.m_SourceUrl=sourceUrl??string.Empty;
            this.m_TermsUrl=termsUrl??string.Empty;
            this.m_RetrievedOnUtc=retrievedOnUtc??string.Empty;
            this.m_GeneratedOnUtc=generatedOnUtc??string.Empty;
            this.m_ContentHashSha256=contentHashSha256??string.Empty;
            this.m_Attribution=attribution??string.Empty;
        }
    }

    /// <summary>
    /// Saturnデモに入る音声・画像・ライセンス証跡の唯一の資産台帳です。
    /// <para>
    /// 実行時にネットワークから取得する機能は持たず、全ての再生対象はこのアセットから
    /// 参照されるPlayer組込済み資産です。Scene: SaturnシーンのPresentation Definitionから参照します。
    /// </para>
    /// </summary>
    [CreateAssetMenu(fileName="SaturnAssetManifest",menuName="Omni/Saturn/Asset Manifest")]
    public sealed class SaturnAssetManifest:ScriptableObject{
        [SerializeField]private SaturnAssetManifestEntry[] m_Entries=Array.Empty<SaturnAssetManifestEntry>();

        /// <summary>台帳行数です。</summary>
        public int EntryCount{
            get{
                return this.m_Entries==null?0:this.m_Entries.Length;
            }
        }

        /// <summary>Saturn Scene Builderとテストが台帳行を原子的に置き換えます。</summary>
        /// <param name="entries">設定する台帳行。nullなら空の台帳にします。</param>
        public void ConfigureEntries(SaturnAssetManifestEntry[] entries){
            this.m_Entries=entries==null
                ?Array.Empty<SaturnAssetManifestEntry>()
                :(SaturnAssetManifestEntry[])entries.Clone();
        }

        /// <summary>台帳IDから行を取得します。</summary>
        /// <param name="assetId">検索する台帳ID。</param>
        /// <param name="entry">見つかった台帳行。</param>
        /// <returns>見つかった場合はtrueです。</returns>
        public bool TryGetEntry(string assetId,out SaturnAssetManifestEntry entry){
            entry=null;
            if(string.IsNullOrWhiteSpace(assetId)||this.m_Entries==null){
                return false;
            }

            for(int i=0;i<this.m_Entries.Length;i++){
                SaturnAssetManifestEntry candidate=this.m_Entries[i];
                if(candidate!=null&&string.Equals(candidate.AssetId,assetId,StringComparison.Ordinal)){
                    entry=candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>台帳IDから再生用AudioClipを取得します。</summary>
        /// <param name="assetId">検索する台帳ID。</param>
        /// <param name="clip">見つかったAudioClip。</param>
        /// <returns>AudioClipとして解決できた場合はtrueです。</returns>
        public bool TryGetAudioClip(string assetId,out AudioClip clip){
            clip=null;
            if(!this.TryGetEntry(assetId,out SaturnAssetManifestEntry entry)){
                return false;
            }

            clip=entry.Asset as AudioClip;
            return clip!=null;
        }

        /// <summary>台帳IDから表示用Spriteを取得します。</summary>
        /// <param name="assetId">検索する台帳ID。</param>
        /// <param name="sprite">見つかったSprite。</param>
        /// <returns>Spriteとして解決できた場合はtrueです。</returns>
        public bool TryGetSprite(string assetId,out Sprite sprite){
            sprite=null;
            if(!this.TryGetEntry(assetId,out SaturnAssetManifestEntry entry)){
                return false;
            }

            sprite=entry.Asset as Sprite;
            return sprite!=null;
        }

        /// <summary>
        /// リリースに必要な台帳情報を検証します。エラーが1件でもあればfalseです。
        /// </summary>
        /// <param name="issues">検出した問題を追記する先。</param>
        /// <returns>リリースを止める問題がなければtrueです。</returns>
        public bool ValidateForRelease(List<SaturnAssetValidationIssue> issues){
            if(issues==null){
                throw new ArgumentNullException(nameof(issues));
            }

            int issueStart=issues.Count;
            if(this.m_Entries==null||this.m_Entries.Length==0){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.ManifestMissing,"",OmniL10n.Tr("The Saturn asset manifest is empty.")));
                return false;
            }

            var ids=new HashSet<string>(StringComparer.Ordinal);
            bool hasLicenseSnapshot=false;
            bool hasDownloadEvidence=false;
            for(int i=0;i<this.m_Entries.Length;i++){
                SaturnAssetManifestEntry entry=this.m_Entries[i];
                if(entry==null){
                    issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,"",OmniL10n.Tr("The manifest has a null row.")));
                    continue;
                }

                this.ValidateEntry(entry,issues);
                if(entry.Kind==SaturnAssetKind.LicenseSnapshot&&entry.RequiredForRelease&&IsReleaseEvidenceTextAsset(entry)){
                    hasLicenseSnapshot=true;
                }

                if(entry.Kind==SaturnAssetKind.DownloadEvidence&&entry.RequiredForRelease&&IsReleaseEvidenceTextAsset(entry)){
                    hasDownloadEvidence=true;
                }
                if(string.IsNullOrWhiteSpace(entry.AssetId)){
                    continue;
                }

                if(!ids.Add(entry.AssetId)){
                    issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.AssetIdDuplicated,entry.AssetId,OmniL10n.Tr("The manifest ID is duplicated.")));
                }
            }
            if(!hasLicenseSnapshot){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.EvidenceTextInvalid,"license-snapshot",OmniL10n.Tr("The manifest is missing a release-ready terms-of-use TextAsset snapshot.")));
            }

            if(!hasDownloadEvidence){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.EvidenceTextInvalid,"download-evidence",OmniL10n.Tr("The manifest is missing a release-ready download evidence TextAsset.")));
            }

            return !HasBlockingIssue(issues,issueStart);
        }

        private void ValidateEntry(SaturnAssetManifestEntry entry,List<SaturnAssetValidationIssue> issues){
            string assetId=entry.AssetId;
            if(string.IsNullOrWhiteSpace(assetId)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.AssetIdMissing,"",OmniL10n.Tr("The manifest ID is empty.")));
            }

            if(!entry.RequiredForRelease){
                return;
            }

            if(entry.Asset==null){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RequiredAssetMissing,assetId,OmniL10n.Tr("The required asset's Unity reference is missing.")));
            }

            if(string.IsNullOrWhiteSpace(entry.SourceUrl)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.SourceUrlMissing,assetId,OmniL10n.Tr("The required asset's source URL is missing.")));
            }

            if(string.IsNullOrWhiteSpace(entry.TermsUrl)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.TermsUrlMissing,assetId,OmniL10n.Tr("The required asset's terms-of-use URL is missing.")));
            }

            if(string.IsNullOrWhiteSpace(entry.RetrievedOnUtc)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.RetrievedOnMissing,assetId,OmniL10n.Tr("The required asset's retrieved-on UTC timestamp is missing.")));
            }

            if(entry.Kind==SaturnAssetKind.GeneratedVoiceWav&&string.IsNullOrWhiteSpace(entry.GeneratedOnUtc)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.GeneratedOnMissing,assetId,OmniL10n.Tr("The VOICEVOX-generated WAV's generated-on UTC timestamp is missing.")));
            }

            if(!IsSha256(entry.ContentHashSha256)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.ContentHashInvalid,assetId,OmniL10n.Tr("The required asset's SHA-256 is not a 64-digit hex value.")));
            }

            if(string.IsNullOrWhiteSpace(entry.Attribution)){
                issues.Add(new SaturnAssetValidationIssue(SaturnAssetValidationSeverity.Error,SaturnAssetValidationCode.AttributionMissing,assetId,OmniL10n.Tr("The required asset's Credits attribution text is missing.")));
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

        /// <summary>台帳の出典・規約・UTC・SHA-256・Creditsを本文にも記録した確定TextAssetだけをrelease証跡として扱います。</summary>
        private static bool IsReleaseEvidenceTextAsset(SaturnAssetManifestEntry entry){
            if(entry==null||!(entry.Asset is TextAsset textAsset)||textAsset.bytes==null||textAsset.bytes.Length==0){
                return false;
            }

            string text=textAsset.text;
            return !string.IsNullOrWhiteSpace(text)&&
                ContainsRecordedEvidence(text,entry.SourceUrl)&&
                ContainsRecordedEvidence(text,entry.TermsUrl)&&
                ContainsRecordedEvidence(text,entry.RetrievedOnUtc)&&
                ContainsRecordedEvidence(text,entry.ContentHashSha256)&&
                ContainsRecordedEvidence(text,entry.Attribution)&&
                text.IndexOf("開発用",StringComparison.Ordinal)<0&&
                text.IndexOf("開発時点",StringComparison.Ordinal)<0&&
                text.IndexOf("実体はまだ",StringComparison.Ordinal)<0&&
                text.IndexOf("実素材導入時",StringComparison.Ordinal)<0&&
                text.IndexOf("リリース前には",StringComparison.Ordinal)<0&&
                text.IndexOf("プレースホルダー",StringComparison.Ordinal)<0&&
                text.IndexOf("placeholder",StringComparison.OrdinalIgnoreCase)<0;

        }

        /// <summary>証跡本文に台帳の確定値が原文一致で記録されているかを判定します。</summary>
        /// <param name="text">検証する証跡本文です。</param>
        /// <param name="recordedValue">台帳に記録した必須値です。</param>
        /// <returns>空でなく本文に含まれる場合はtrueです。</returns>
        private static bool ContainsRecordedEvidence(string text,string recordedValue){
            return !string.IsNullOrWhiteSpace(recordedValue)&&text.IndexOf(recordedValue,StringComparison.Ordinal)>=0;
        }
        private static bool IsSha256(string value){
            if(string.IsNullOrEmpty(value)||value.Length!=64){
                return false;
            }

            for(int i=0;i<value.Length;i++){
                char c=value[i];
                bool isDigit=c>='0'&&c<='9';
                bool isLower=c>='a'&&c<='f';
                bool isUpper=c>='A'&&c<='F';
                if(!isDigit&&!isLower&&!isUpper){
                    return false;
                }
            }

            return true;
        }
    }
}
