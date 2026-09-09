using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Saturn.Presentation.Tests{
    /// <summary>
    /// Saturn通信台本・資産台帳・プロフィールの決定性とrelease validationを固定します。
    /// </summary>
    public sealed class SaturnPresentationEvaluatorTests{
        private const string Hash64="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string SourceUrl="https://example.invalid/source";
        private const string TermsUrl="https://example.invalid/terms";
        private const string RetrievedOnUtc="2026-08-27T00:00:00Z";
        private const string Attribution="Test attribution";
        private const string ReleaseEvidenceText=SourceUrl+"\n"+TermsUrl+"\n"+RetrievedOnUtc+"\n"+Hash64+"\n"+Attribution;

        [Test]
        /// <summary>同じDefinitionとSequenceTimeは同じ字幕・立ち絵状態を返します。</summary>
        public void Evaluate_SameDefinitionAndTime_ReturnsSamePresentationFrame(){
            VoicePresentationProfileAsset profile=ScriptableObject.CreateInstance<VoicePresentationProfileAsset>();
            SaturnPresentationDefinition definition=ScriptableObject.CreateInstance<SaturnPresentationDefinition>();
            try{
                SaturnVoiceCue cue=SaturnVoiceCue.Create("comm-01",10.0,4.0,"voice-01","リングの観測を開始します。",0.8f);
                definition.Configure("Presentation Test",profile,null,"",new[]{cue});
                ConfigureProfileVoiceLine(profile,"comm-01","profile-voice-01","プロフィール差し替え字幕",0.6f,true);

                SaturnPresentationFrame first=SaturnPresentationEvaluator.Evaluate(definition,11.0);
                SaturnPresentationFrame second=SaturnPresentationEvaluator.Evaluate(definition,11.0);

                Assert.That(first.SequenceTime,Is.EqualTo(second.SequenceTime));
                Assert.That(first.ActiveVoiceCueIndex,Is.EqualTo(second.ActiveVoiceCueIndex));
                Assert.That(first.SpeakerName,Is.EqualTo(second.SpeakerName));
                Assert.That(first.Subtitle,Is.EqualTo(second.Subtitle));
                Assert.That(first.SubtitleAlpha,Is.EqualTo(second.SubtitleAlpha));
                Assert.That(first.ShowPortrait,Is.EqualTo(second.ShowPortrait));
                Assert.That(first.HasActiveVoiceCue,Is.True);
                Assert.That(first.Subtitle,Is.EqualTo("プロフィール差し替え字幕"));
            }finally{
                Object.DestroyImmediate(definition);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        /// <summary>台本キューは開始／終了境界とフェードをSequenceTimeだけから判定します。</summary>
        public void VoiceCue_SequenceTimeBoundaries_AreDeterministic(){
            SaturnVoiceCue cue=SaturnVoiceCue.Create("comm-02",10.0,4.0,"voice-02","通信テスト",1.0f);

            Assert.That(cue.IsActiveAt(9.999999),Is.False);
            Assert.That(cue.IsActiveAt(10.0),Is.True);
            Assert.That(cue.IsActiveAt(13.999999),Is.True);
            Assert.That(cue.IsActiveAt(14.0),Is.False);
            Assert.That(cue.EvaluateSubtitleAlpha(10.0),Is.EqualTo(0.0f));
            Assert.That(cue.EvaluateSubtitleAlpha(10.15),Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(cue.EvaluateSubtitleAlpha(13.9),Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(cue.EvaluateSubtitleAlpha(14.0),Is.EqualTo(0.0f));
        }

        [Test]
        /// <summary>必須WAV・BGM・立ち絵・Creditsが揃った台帳はrelease validationを通ります。</summary>
        public void ValidateForRelease_CompletePresentation_ReturnsTrue(){
            AudioClip clip=AudioClip.Create("audio",4410,1,44100,false);
            Texture2D texture=new Texture2D(4,4,TextureFormat.RGBA32,false);
            Sprite portrait=Sprite.Create(texture,new Rect(0.0f,0.0f,4.0f,4.0f),new Vector2(0.5f,0.5f));
            TextAsset licenseSnapshot=new TextAsset(ReleaseEvidenceText);
            TextAsset downloadEvidence=new TextAsset(ReleaseEvidenceText);
            SaturnAssetManifest manifest=ScriptableObject.CreateInstance<SaturnAssetManifest>();
            VoicePresentationProfileAsset profile=ScriptableObject.CreateInstance<VoicePresentationProfileAsset>();
            SaturnPresentationDefinition definition=ScriptableObject.CreateInstance<SaturnPresentationDefinition>();
            try{
                ConfigureManifest(manifest,clip,portrait,licenseSnapshot,downloadEvidence);
                ConfigureProfile(profile);
                ConfigurePresentation(definition,profile,manifest);

                var issues=new List<SaturnAssetValidationIssue>();
                bool valid=definition.ValidateForRelease(issues);

                Assert.That(valid,Is.True,DescribeIssues(issues));
                Assert.That(issues,Is.Empty);
            }finally{
                Object.DestroyImmediate(definition);
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(manifest);
                Object.DestroyImmediate(portrait);
                Object.DestroyImmediate(licenseSnapshot);
                Object.DestroyImmediate(downloadEvidence);
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(clip);
            }
        }

        [Test]
        /// <summary>VOICEVOX生成WAVが5件未満なら、他の台帳資産が揃っていてもrelease validationを失敗させます。</summary>
        public void ValidateForRelease_FourVoiceWavs_ReturnsCountMismatch(){
            AudioClip clip=AudioClip.Create("audio",4410,1,44100,false);
            Texture2D texture=new Texture2D(4,4,TextureFormat.RGBA32,false);
            Sprite portrait=Sprite.Create(texture,new Rect(0.0f,0.0f,4.0f,4.0f),new Vector2(0.5f,0.5f));
            TextAsset licenseSnapshot=new TextAsset(ReleaseEvidenceText);
            TextAsset downloadEvidence=new TextAsset(ReleaseEvidenceText);
            SaturnAssetManifest manifest=ScriptableObject.CreateInstance<SaturnAssetManifest>();
            VoicePresentationProfileAsset profile=ScriptableObject.CreateInstance<VoicePresentationProfileAsset>();
            SaturnPresentationDefinition definition=ScriptableObject.CreateInstance<SaturnPresentationDefinition>();
            try{
                ConfigureManifest(manifest,clip,portrait,licenseSnapshot,downloadEvidence);
                ConfigureProfile(profile);
                ConfigurePresentation(definition,profile,manifest,4);

                var issues=new List<SaturnAssetValidationIssue>();
                bool valid=definition.ValidateForRelease(issues);

                Assert.That(valid,Is.False);
                Assert.That(issues.Exists(issue=>issue.Code==SaturnAssetValidationCode.RequiredAssetCountMismatch&&issue.AssetId=="voice-wavs"&&issue.IsBlocking),Is.True);
            }finally{
                Object.DestroyImmediate(definition);
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(manifest);
                Object.DestroyImmediate(portrait);
                Object.DestroyImmediate(licenseSnapshot);
                Object.DestroyImmediate(downloadEvidence);
                Object.DestroyImmediate(texture);
                Object.DestroyImmediate(clip);
            }
        }

        [Test]
        /// <summary>未設定台帳は無音フォールバックではなくrelease validation失敗として扱います。</summary>
        public void ValidateForRelease_MissingManifest_ReturnsBlockingIssue(){
            SaturnPresentationDefinition definition=ScriptableObject.CreateInstance<SaturnPresentationDefinition>();
            try{
                var issues=new List<SaturnAssetValidationIssue>();
                bool valid=definition.ValidateForRelease(issues);

                Assert.That(valid,Is.False);
                Assert.That(issues.Exists(issue=>issue.Code==SaturnAssetValidationCode.ManifestMissing&&issue.IsBlocking),Is.True);
            }finally{
                Object.DestroyImmediate(definition);
            }
        }

        private static void ConfigureManifest(SaturnAssetManifest manifest,AudioClip clip,Sprite portrait,TextAsset licenseSnapshot,TextAsset downloadEvidence){
            SerializedObject serialized=new SerializedObject(manifest);
            SerializedProperty entries=serialized.FindProperty("m_Entries");
            entries.arraySize=12;
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(0),"voice-01",SaturnAssetKind.GeneratedVoiceWav,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(1),"voice-02",SaturnAssetKind.GeneratedVoiceWav,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(2),"voice-03",SaturnAssetKind.GeneratedVoiceWav,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(3),"voice-04",SaturnAssetKind.GeneratedVoiceWav,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(4),"voice-05",SaturnAssetKind.GeneratedVoiceWav,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(5),SaturnPresentationDefinition.DefaultBackgroundMusicAssetId,SaturnAssetKind.BackgroundMusic,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(6),SaturnPresentationDefinition.DefaultMicrophoneBeepAssetId,SaturnAssetKind.SoundEffect,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(7),SaturnPresentationDefinition.DefaultAlarmAmbienceAssetId,SaturnAssetKind.SoundEffect,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(8),SaturnPresentationDefinition.DefaultUiBeepsAssetId,SaturnAssetKind.SoundEffect,clip,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(9),"portrait-01",SaturnAssetKind.Portrait,portrait,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(10),"license-snapshot",SaturnAssetKind.LicenseSnapshot,licenseSnapshot,true);
            ConfigureManifestEntry(entries.GetArrayElementAtIndex(11),"download-evidence",SaturnAssetKind.DownloadEvidence,downloadEvidence,true);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigureManifestEntry(SerializedProperty entry,string assetId,SaturnAssetKind kind,Object asset,bool required){
            entry.FindPropertyRelative("m_AssetId").stringValue=assetId;
            entry.FindPropertyRelative("m_Kind").enumValueIndex=(int)kind;
            entry.FindPropertyRelative("m_Asset").objectReferenceValue=asset;
            entry.FindPropertyRelative("m_RequiredForRelease").boolValue=required;
            entry.FindPropertyRelative("m_SourceUrl").stringValue=SourceUrl;
            entry.FindPropertyRelative("m_TermsUrl").stringValue=TermsUrl;
            entry.FindPropertyRelative("m_RetrievedOnUtc").stringValue=RetrievedOnUtc;
            entry.FindPropertyRelative("m_GeneratedOnUtc").stringValue=RetrievedOnUtc;
            entry.FindPropertyRelative("m_ContentHashSha256").stringValue=Hash64;
            entry.FindPropertyRelative("m_Attribution").stringValue=Attribution;
        }

        private static void ConfigureProfile(VoicePresentationProfileAsset profile){
            SerializedObject serialized=new SerializedObject(profile);
            serialized.FindProperty("m_ProfileId").stringValue="voicevox-kyushu-sora-normal";
            serialized.FindProperty("m_DisplayName").stringValue="VOICEVOX:九州そら";
            serialized.FindProperty("m_SpeakerName").stringValue="九州そら";
            serialized.FindProperty("m_StyleName").stringValue="ノーマル";
            serialized.FindProperty("m_StyleId").intValue=16;
            serialized.FindProperty("m_VoicevoxVersion").stringValue="0.0.0-test";
            serialized.FindProperty("m_PortraitAssetId").stringValue="portrait-01";
            serialized.FindProperty("m_RequiredCreditLine").stringValue="VOICEVOX:九州そら";
            SerializedProperty voiceLines=serialized.FindProperty("m_VoiceLines");
            voiceLines.arraySize=1;
            SerializedProperty line=voiceLines.GetArrayElementAtIndex(0);
            line.FindPropertyRelative("m_CueId").stringValue="comm-01";
            line.FindPropertyRelative("m_GeneratedWavAssetId").stringValue="voice-01";
            line.FindPropertyRelative("m_Subtitle").stringValue="プロフィール通信テスト";
            line.FindPropertyRelative("m_Volume").floatValue=1.0f;
            line.FindPropertyRelative("m_ShowPortrait").boolValue=true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigurePresentation(SaturnPresentationDefinition definition,VoicePresentationProfileAsset profile,SaturnAssetManifest manifest,int voiceCueCount=SaturnPresentationDefinition.RequiredGeneratedVoiceWavCountForRelease){
            SerializedObject serialized=new SerializedObject(definition);
            serialized.FindProperty("m_VoiceProfile").objectReferenceValue=profile;
            serialized.FindProperty("m_AssetManifest").objectReferenceValue=manifest;
            serialized.FindProperty("m_BackgroundMusicAssetId").stringValue=SaturnPresentationDefinition.DefaultBackgroundMusicAssetId;
            serialized.FindProperty("m_DurationSeconds").stringValue="180";
            SerializedProperty soundEffects=serialized.FindProperty("m_RequiredSoundEffectAssetIds");
            soundEffects.arraySize=3;
            soundEffects.GetArrayElementAtIndex(0).stringValue=SaturnPresentationDefinition.DefaultMicrophoneBeepAssetId;
            soundEffects.GetArrayElementAtIndex(1).stringValue=SaturnPresentationDefinition.DefaultAlarmAmbienceAssetId;
            soundEffects.GetArrayElementAtIndex(2).stringValue=SaturnPresentationDefinition.DefaultUiBeepsAssetId;
            SerializedProperty voiceCues=serialized.FindProperty("m_VoiceCues");
            voiceCues.arraySize=voiceCueCount;
            for(int i=0;i<voiceCueCount;i++){
                SerializedProperty cue=voiceCues.GetArrayElementAtIndex(i);
                cue.FindPropertyRelative("m_CueId").stringValue=$"comm-{i+1:D2}";
                cue.FindPropertyRelative("m_StartSequenceSeconds").stringValue=
                    (1+i*4).ToString(CultureInfo.InvariantCulture);
                cue.FindPropertyRelative("m_DurationSeconds").stringValue="2";
                cue.FindPropertyRelative("m_GeneratedWavAssetId").stringValue=$"voice-{i+1:D2}";
                cue.FindPropertyRelative("m_Subtitle").stringValue=$"通信テスト {i+1}";
                cue.FindPropertyRelative("m_SubtitleFadeInSeconds").floatValue=0.1f;
                cue.FindPropertyRelative("m_SubtitleFadeOutSeconds").floatValue=0.1f;
                cue.FindPropertyRelative("m_Volume").floatValue=1.0f;
                cue.FindPropertyRelative("m_ShowPortrait").boolValue=true;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void ConfigureProfileVoiceLine(VoicePresentationProfileAsset profile,string cueId,string generatedWavAssetId,string subtitle,float volume,bool showPortrait){
            SerializedObject serialized=new SerializedObject(profile);
            SerializedProperty lines=serialized.FindProperty("m_VoiceLines");
            lines.arraySize=1;
            SerializedProperty line=lines.GetArrayElementAtIndex(0);
            line.FindPropertyRelative("m_CueId").stringValue=cueId;
            line.FindPropertyRelative("m_GeneratedWavAssetId").stringValue=generatedWavAssetId;
            line.FindPropertyRelative("m_Subtitle").stringValue=subtitle;
            line.FindPropertyRelative("m_Volume").floatValue=volume;
            line.FindPropertyRelative("m_ShowPortrait").boolValue=showPortrait;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static string DescribeIssues(List<SaturnAssetValidationIssue> issues){
            if(issues.Count==0){
                return "問題はありません。";
            }

            return string.Join("\n",issues);
        }
    }
}
