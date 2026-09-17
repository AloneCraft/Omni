using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Saturn.Presentation.Tests{
    /// <summary>
    /// Saturnデモの資産台帳とVOICEVOXプロフィールに対するrelease必須情報を検証します。
    /// </summary>
    public sealed class SaturnReleaseAssetValidationTests{
        private const string Hash64="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        [Test]
        /// <summary>開発用または未確定のTextAssetを証跡として登録してもrelease validationは通しません。</summary>
        public void ValidateForRelease_DevelopmentEvidenceTextAssets_ReturnsEvidenceTextInvalid(){
            TextAsset licenseSnapshot=new TextAsset(CreateReleaseEvidenceText("この規約スナップショットは開発用です。"));
            TextAsset downloadEvidence=new TextAsset(CreateReleaseEvidenceText("この取得証跡は実体はまだ未確定です。"));
            SaturnAssetManifest manifest=ScriptableObject.CreateInstance<SaturnAssetManifest>();
            try{
                manifest.ConfigureEntries(new[]{
                    CreateReleaseEntry("license-snapshot",SaturnAssetKind.LicenseSnapshot,licenseSnapshot),
                    CreateReleaseEntry("download-evidence",SaturnAssetKind.DownloadEvidence,downloadEvidence),
                });

                var issues=new List<SaturnAssetValidationIssue>();
                bool valid=manifest.ValidateForRelease(issues);

                Assert.That(valid,Is.False);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.EvidenceTextInvalid,"license-snapshot"),Is.True);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.EvidenceTextInvalid,"download-evidence"),Is.True);
            }finally{
                Object.DestroyImmediate(manifest);
                Object.DestroyImmediate(downloadEvidence);
                Object.DestroyImmediate(licenseSnapshot);
            }
        }

        [Test]
        /// <summary>release必須台帳行は出典・規約・取得UTC・SHA-256・Creditsをすべて記録しなければなりません。</summary>
        public void ValidateForRelease_RequiredEntryWithoutProvenance_ReturnsMetadataIssues(){
            AudioClip backgroundMusic=AudioClip.Create("background-music",4410,1,44100,false);
            TextAsset licenseSnapshot=new TextAsset(CreateReleaseEvidenceText("確定した利用規約の記録です。"));
            TextAsset downloadEvidence=new TextAsset(CreateReleaseEvidenceText("確定した取得日時とダウンロード証跡です。"));
            SaturnAssetManifest manifest=ScriptableObject.CreateInstance<SaturnAssetManifest>();
            try{
                var incompleteEntry=new SaturnAssetManifestEntry();
                incompleteEntry.Configure(
                    "background-music",
                    SaturnAssetKind.BackgroundMusic,
                    backgroundMusic,
                    true,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    string.Empty);
                manifest.ConfigureEntries(new[]{
                    incompleteEntry,
                    CreateReleaseEntry("license-snapshot",SaturnAssetKind.LicenseSnapshot,licenseSnapshot),
                    CreateReleaseEntry("download-evidence",SaturnAssetKind.DownloadEvidence,downloadEvidence),
                });

                var issues=new List<SaturnAssetValidationIssue>();
                bool valid=manifest.ValidateForRelease(issues);

                Assert.That(valid,Is.False);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.SourceUrlMissing,"background-music"),Is.True);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.TermsUrlMissing,"background-music"),Is.True);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.RetrievedOnMissing,"background-music"),Is.True);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.ContentHashInvalid,"background-music"),Is.True);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.AttributionMissing,"background-music"),Is.True);
            }finally{
                Object.DestroyImmediate(manifest);
                Object.DestroyImmediate(downloadEvidence);
                Object.DestroyImmediate(licenseSnapshot);
                Object.DestroyImmediate(backgroundMusic);
            }
        }

        [Test]
        /// <summary>VOICEVOXプロフィールはstyle ID・生成版・立ち絵台帳IDの各欠落を専用コードで報告します。</summary>
        public void ValidateForRelease_ProfileMissingReleaseFields_ReturnsDedicatedValidationCodes(){
            VoicePresentationProfileAsset profile=ScriptableObject.CreateInstance<VoicePresentationProfileAsset>();
            try{
                var issues=new List<SaturnAssetValidationIssue>();
                bool valid=profile.ValidateForRelease(null,issues);

                Assert.That(valid,Is.False);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.VoiceProfileStyleIdMissing,profile.ProfileId),Is.True);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.VoiceProfileVersionMissing,profile.ProfileId),Is.True);
                Assert.That(ContainsBlockingIssue(issues,SaturnAssetValidationCode.PortraitAssetIdMissing,profile.ProfileId),Is.True);
            }finally{
                Object.DestroyImmediate(profile);
            }
        }

        private static SaturnAssetManifestEntry CreateReleaseEntry(string assetId,SaturnAssetKind kind,Object asset){
            var entry=new SaturnAssetManifestEntry();
            entry.Configure(
                assetId,
                kind,
                asset,
                true,
                "https://example.invalid/source",
                "https://example.invalid/terms",
                "2026-08-27T00:00:00Z",
                string.Empty,
                Hash64,
                "Test attribution");
            return entry;
        }


        private static string CreateReleaseEvidenceText(string description){
            return string.Join("\n",new[]{
                description,
                "Source: https://example.invalid/source",
                "Terms: https://example.invalid/terms",
                "Retrieved: 2026-08-27T00:00:00Z",
                $"SHA-256: {Hash64}",
                "Credit: Test attribution",
            });
        }
        private static bool ContainsBlockingIssue(List<SaturnAssetValidationIssue> issues,SaturnAssetValidationCode code,string assetId){
            return issues.Exists(issue=>issue.IsBlocking&&issue.Code==code&&issue.AssetId==assetId);
        }
    }
}
