using System;
using Omni.Localization;
using System.Security.Cryptography;
using System.Text;
using Omni.Celestial;
using UnityEditor;
using UnityEngine;

namespace Omni.Saturn.Editor{
    /// <summary>
    /// Saturn Scene Builderが使うDefinition Asset群です。生成済みAssetを削除・置換せず、
    /// 初回だけ安全な既定値を入れるため、実音源やユーザーの承認済み台帳を上書きしません。
    /// </summary>
    internal readonly struct SaturnDefinitionAssets{
        /// <summary>共有天体定数のAuthoring SoTです。</summary>
        internal readonly CelestialCatalogAsset CelestialCatalog;

        /// <summary>リングの実寸・セル窓Authoringです。</summary>
        internal readonly SaturnRingDefinitionAsset RingDefinition;

        /// <summary>Standard 180秒ショーAuthoringです。</summary>
        internal readonly SaturnShowDefinitionAsset ShowDefinition;

        /// <summary>SeedとResident数を持つデモAuthoringです。</summary>
        internal readonly SaturnDemoDefinitionAsset DemoDefinition;

        /// <summary>通信役の差し替え可能なプロフィールです。</summary>
        internal readonly VoicePresentationProfileAsset VoiceProfile;

        /// <summary>音源・画像・規約証跡の台帳です。</summary>
        internal readonly SaturnAssetManifest AssetManifest;

        /// <summary>字幕・BGM・台帳の演出定義です。</summary>
        internal readonly SaturnPresentationDefinition PresentationDefinition;

        /// <summary>Definition Asset群を構築します。</summary>
        internal SaturnDefinitionAssets(
            CelestialCatalogAsset celestialCatalog,
            SaturnRingDefinitionAsset ringDefinition,
            SaturnShowDefinitionAsset showDefinition,
            SaturnDemoDefinitionAsset demoDefinition,
            VoicePresentationProfileAsset voiceProfile,
            SaturnAssetManifest assetManifest,
            SaturnPresentationDefinition presentationDefinition){
            this.CelestialCatalog=celestialCatalog;
            this.RingDefinition=ringDefinition;
            this.ShowDefinition=showDefinition;
            this.DemoDefinition=demoDefinition;
            this.VoiceProfile=voiceProfile;
            this.AssetManifest=assetManifest;
            this.PresentationDefinition=presentationDefinition;
        }
    }

    /// <summary>
    /// Saturn StandardデモのDefinition Assetを初回生成します。
    /// Scene: <c>Assets/Scenes/Saturn/Saturn.unity</c> の <c>Saturn Demo</c> は、ここで得た
    /// <see cref="SaturnDemoDefinitionAsset"/> と <see cref="SaturnPresentationDefinition"/>だけを参照します。
    /// </summary>
    internal static class SaturnDefinitionAssetBuilder{
        internal const string ConfigurationFolder=SaturnAssetUtility.RootFolder+"/Configuration";
        internal const string CelestialCatalogPath=CelestialCatalogRuntime.AssetPath;
        internal const string RingDefinitionPath=SaturnRingSnapshotProvider.AssetPath;
        internal const string ShowDefinitionPath=ConfigurationFolder+"/SaturnShowDefinition.asset";
        internal const string DemoDefinitionPath=ConfigurationFolder+"/SaturnDemoDefinition.asset";
        internal const string VoiceProfilePath=ConfigurationFolder+"/VoicePresentationProfile.asset";
        internal const string AssetManifestPath=ConfigurationFolder+"/SaturnAssetManifest.asset";
        internal const string PresentationDefinitionPath=ConfigurationFolder+"/SaturnPresentation.asset";
        internal const string LicenseSourceSnapshotPath=ConfigurationFolder+"/SaturnLicenseSourceSnapshot.txt";
        internal const string DownloadEvidencePath=ConfigurationFolder+"/SaturnDownloadEvidence.txt";

        private const string SourceRecordRetrievedOnUtc="2026-08-27T00:00:00Z";

        /// <summary>
        /// Saturn Sceneに必要なDefinition Asset一式を生成または読み込みます。
        /// </summary>
        /// <returns>Scene Builderが配線するAsset群。</returns>
        internal static SaturnDefinitionAssets BuildAll(){
            SaturnAssetUtility.EnsureFolder(ConfigurationFolder);

            CelestialCatalogAsset catalog=AssetDatabase.LoadAssetAtPath<CelestialCatalogAsset>(CelestialCatalogPath);
            if(catalog==null){
                throw new InvalidOperationException(OmniL10n.Tr("The shared CelestialCatalogAsset was not found: {0}",CelestialCatalogPath));
            }

            if(!catalog.TryCreateSnapshot(out _,out CelestialCatalogValidationResult catalogValidation)){
                throw new InvalidOperationException(OmniL10n.Tr("The shared CelestialCatalogAsset is invalid: {0}",catalogValidation.ToDisplayString()));
            }

            SaturnRingDefinitionAsset ring=AssetDatabase.LoadAssetAtPath<SaturnRingDefinitionAsset>(RingDefinitionPath);
            if(ring==null){
                throw new InvalidOperationException(OmniL10n.Tr("The shared SaturnRingDefinitionAsset was not found: {0}",RingDefinitionPath));
            }

            if(!ring.TryCreateCoreDefinition(out _,out string ringError)){
                throw new InvalidOperationException(OmniL10n.Tr("The shared SaturnRingDefinitionAsset is invalid: {0}",ringError));
            }

            SaturnShowDefinitionAsset show=SaturnAssetUtility.LoadOrCreateAsset<SaturnShowDefinitionAsset>(ShowDefinitionPath,out bool showCreated);
            if(showCreated){
                show.ConfigureForEditor(180.0,1000.0,0.0,0.00015);
                EditorUtility.SetDirty(show);
            }

            SaturnDemoDefinitionAsset demo=SaturnAssetUtility.LoadOrCreateAsset<SaturnDemoDefinitionAsset>(DemoDefinitionPath,out bool demoCreated);
            if(demoCreated){
                demo.ConfigureForEditor(catalog,"Saturn",1369911334U,1U,1000000,ring,show,0.25f,3.0f,0.0f,2.0f,3.7931187e16);
                EditorUtility.SetDirty(demo);
            }

            VoicePresentationProfileAsset voice=SaturnAssetUtility.LoadOrCreateAsset<VoicePresentationProfileAsset>(VoiceProfilePath,out bool voiceCreated);
            SaturnAssetManifest manifest=SaturnAssetUtility.LoadOrCreateAsset<SaturnAssetManifest>(AssetManifestPath,out bool manifestCreated);
            if(manifestCreated){
                TextAsset licenseSnapshot=LoadEvidenceTextAsset(LicenseSourceSnapshotPath);
                TextAsset downloadEvidence=LoadEvidenceTextAsset(DownloadEvidencePath);
                ConfigureInitialManifest(manifest,licenseSnapshot,downloadEvidence);
                EditorUtility.SetDirty(manifest);
            }

            SaturnVoiceCue[] defaultVoiceCues=CreateDefaultVoiceCues();
            if(voiceCreated){
                ConfigureDefaultVoiceLines(voice,defaultVoiceCues);
                EditorUtility.SetDirty(voice);
            }

            SaturnPresentationDefinition presentation=SaturnAssetUtility.LoadOrCreateAsset<SaturnPresentationDefinition>(PresentationDefinitionPath,out bool presentationCreated);
            if(presentationCreated){
                presentation.Configure(
                    "Saturn Standard 180s",
                    voice,
                    manifest,
                    SaturnPresentationDefinition.DefaultBackgroundMusicAssetId,
                    defaultVoiceCues);
                EditorUtility.SetDirty(presentation);
            }

            return new SaturnDefinitionAssets(catalog,ring,show,demo,voice,manifest,presentation);
        }

        /// <summary>
        /// 実WAVが取り込まれる前にも字幕時刻を確認できる最小通信台本です。
        /// 台帳IDは固定であり、実資産未設定時にはrelease validationが意図どおり失敗します。
        /// </summary>
        /// <returns>時系列順の通信台本キュー。</returns>
        private static SaturnVoiceCue[] CreateDefaultVoiceCues(){
            return new[]{
                SaturnVoiceCue.Create("intro",5.0,6.0,"voicevox-kyushu-sora-intro","こちら観測管制。土星リングの近接観測を開始します。"),
                SaturnVoiceCue.Create("structure",42.0,7.0,"voicevox-kyushu-sora-structure","リングは一枚の板ではなく、無数の粒子が作る動的な構造です。"),
                SaturnVoiceCue.Create("culling",118.0,7.0,"voicevox-kyushu-sora-culling","同じ粒子群を、視点ごとに必要な分だけ描画しています。"),
                SaturnVoiceCue.Create("comparison",144.0,7.0,"voicevox-kyushu-sora-comparison","比較モードを切り替え、カリング結果の差を確認します。"),
                SaturnVoiceCue.Create("outro",170.0,6.0,"voicevox-kyushu-sora-outro","観測終了。すべての結果は同じSeedと時刻から再現できます。"),
            };
        }

        /// <summary>
        /// 新規作成した九州そらプロフィールへ、ショー固有のWAV・字幕・立ち絵行を設定します。
        /// 既存プロフィールは承認済みの音源台帳を保持し得るため、このBuilderから変更しません。
        /// </summary>
        /// <param name="profile">初期化対象の新規プロフィール。</param>
        /// <param name="cues">時系列順の既定通信キュー。</param>
        private static void ConfigureDefaultVoiceLines(VoicePresentationProfileAsset profile,SaturnVoiceCue[] cues){
            if(profile==null){
                return;
            }

            SerializedObject serializedProfile=new SerializedObject(profile);
            SerializedProperty lines=serializedProfile.FindProperty("m_VoiceLines");
            int count=cues==null?0:cues.Length;
            lines.arraySize=count;
            for(int i=0;i<count;i++){
                SerializedProperty line=lines.GetArrayElementAtIndex(i);
                SaturnVoiceCue cue=cues[i];
                line.FindPropertyRelative("m_CueId").stringValue=cue.CueId;
                line.FindPropertyRelative("m_GeneratedWavAssetId").stringValue=cue.GeneratedWavAssetId;
                line.FindPropertyRelative("m_Subtitle").stringValue=cue.Subtitle;
                line.FindPropertyRelative("m_Volume").floatValue=cue.Volume;
                line.FindPropertyRelative("m_ShowPortrait").boolValue=cue.ShowPortrait;
            }

            serializedProfile.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 新規台帳へ、実素材の導入前から必要な出典・規約・取得証跡のTextAssetを登録します。
        /// BGM、WAV、立ち絵、SFXはここでは登録しないため、release validationは実素材導入まで失敗します。
        /// </summary>
        /// <param name="manifest">初期化対象の新規台帳。</param>
        /// <param name="licenseSnapshot">規約の出典を固定するTextAsset。</param>
        /// <param name="downloadEvidence">採用素材の取得元を固定するTextAsset。</param>
        private static void ConfigureInitialManifest(SaturnAssetManifest manifest,TextAsset licenseSnapshot,TextAsset downloadEvidence){
            SerializedObject serializedManifest=new SerializedObject(manifest);
            SerializedProperty entries=serializedManifest.FindProperty("m_Entries");
            entries.arraySize=2;
            ConfigureManifestEntry(
                entries.GetArrayElementAtIndex(0),
                "license-source-snapshot",
                SaturnAssetKind.LicenseSnapshot,
                licenseSnapshot,
                "https://voicevox.hiroshiba.jp/term/",
                "https://voicevox.hiroshiba.jp/term/",
                "VOICEVOX:九州そら — Saturnデモ利用規約出典固定");
            ConfigureManifestEntry(
                entries.GetArrayElementAtIndex(1),
                "saturn-download-evidence",
                SaturnAssetKind.DownloadEvidence,
                downloadEvidence,
                "https://pixabay.com/music/ambient-space-ambient-cinematic-music-338203/",
                "https://pixabay.com/service/license-summary/",
                "Saturnデモ採用素材の取得元固定");
            serializedManifest.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>資産台帳の必須メタデータをTextAssetから設定します。</summary>
        private static void ConfigureManifestEntry(SerializedProperty entry,string assetId,SaturnAssetKind kind,TextAsset asset,string sourceUrl,string termsUrl,string attribution){
            entry.FindPropertyRelative("m_AssetId").stringValue=assetId;
            entry.FindPropertyRelative("m_Kind").enumValueIndex=(int)kind;
            entry.FindPropertyRelative("m_Asset").objectReferenceValue=asset;
            entry.FindPropertyRelative("m_RequiredForRelease").boolValue=true;
            entry.FindPropertyRelative("m_SourceUrl").stringValue=sourceUrl;
            entry.FindPropertyRelative("m_TermsUrl").stringValue=termsUrl;
            entry.FindPropertyRelative("m_RetrievedOnUtc").stringValue=SourceRecordRetrievedOnUtc;
            entry.FindPropertyRelative("m_GeneratedOnUtc").stringValue="";
            entry.FindPropertyRelative("m_ContentHashSha256").stringValue=ComputeTextAssetHash(asset);
            entry.FindPropertyRelative("m_Attribution").stringValue=attribution;
        }

        /// <summary>固定証跡TextAssetを同期importして読み込みます。</summary>
        private static TextAsset LoadEvidenceTextAsset(string assetPath){
            AssetDatabase.ImportAsset(assetPath,ImportAssetOptions.ForceSynchronousImport);
            TextAsset asset=AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
            if(asset==null){
                throw new InvalidOperationException(OmniL10n.Tr("Could not read the Saturn asset evidence: {0}",assetPath));
            }

            return asset;
        }

        /// <summary>TextAssetのUTF-8本文から小文字SHA-256を計算します。</summary>
        private static string ComputeTextAssetHash(TextAsset asset){
            if(asset==null){
                return string.Empty;
            }

            byte[] content=Encoding.UTF8.GetBytes(asset.text??string.Empty);
            using(SHA256 sha256=SHA256.Create()){
                byte[] hash=sha256.ComputeHash(content);
                return BitConverter.ToString(hash).Replace("-",string.Empty).ToLowerInvariant();
            }
        }
    }
}
