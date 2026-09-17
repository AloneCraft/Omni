using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omni.Saturn.PlayMode.Tests{
    /// <summary>
    /// Saturn通信Presentationの実AudioSource・GameObjectライフサイクルをPlayModeで検証します。
    /// <para>
    /// Scene: <c>Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity</c> の <c>Saturn Presentation</c> と
    /// <c>Saturn Audio</c> に付くコンポーネントと同じ構成を、テスト内の一時GameObjectで再現します。
    /// 外部WAVやVOICEVOX Engineには依存せず、メモリ上で生成したAudioClipだけを使います。
    /// </para>
    /// </summary>
    public sealed class SaturnPresentationPlayModeTests{
        private const string BackgroundMusicAssetId="playmode-background-music";
        private const string VoiceAssetId="playmode-generated-voice";
        private const string VoiceCueId="playmode-voice-cue";
        private const int SampleRate=44100;

        /// <summary>
        /// 前進再生で開始点を跨いだ通信だけを1回再生し、seekと逆再生を経ても再発火しないことを確認します。
        /// </summary>
        [UnityTest,Category("PlayMode")]
        public IEnumerator VoiceCue_ForwardPlaybackFiresOnce_SeekAndReverseDoNotRefire(){
            SaturnPresentationDefinition definition=CreatePresentationDefinition(out SaturnAssetManifest manifest,out AudioClip backgroundMusic,out AudioClip voiceWav);
            GameObject audioRoot=new GameObject("Saturn Presentation PlayMode Voice Test");
            try{
                audioRoot.AddComponent<AudioListener>();
                AudioSource backgroundMusicSource=audioRoot.AddComponent<AudioSource>();
                AudioSource voiceSource=audioRoot.AddComponent<AudioSource>();
                SaturnSequenceAudioController controller=audioRoot.AddComponent<SaturnSequenceAudioController>();
                controller.Configure(definition,backgroundMusicSource,voiceSource);

                yield return null;
                controller.BeginNewPlayback(0.0);
                controller.Evaluate(0.0,1.0,true);
                Assert.That(controller.VoiceCueFireCount,Is.EqualTo(1));

                yield return null;
                controller.Evaluate(1.0,0.25,false);
                controller.Evaluate(0.25,1.25,true);

                Assert.That(controller.VoiceCueFireCount,Is.EqualTo(1));
                Assert.That(controller.VoiceCueSuppressedCount,Is.EqualTo(1));
                Assert.That(controller.MissingAssetCount,Is.EqualTo(0));
            }finally{
                DestroyPresentationTestObjects(audioRoot,definition,manifest,backgroundMusic,voiceWav);
            }
        }

        /// <summary>
        /// BGMの再生位置が通常再生と時間差の大きい更新のいずれでもSequenceTimeから50ms以内へ同期することを確認します。
        /// </summary>
        [UnityTest,Category("PlayMode")]
        public IEnumerator BackgroundMusic_SequenceTimeChanges_SynchronizesWithinFiftyMilliseconds(){
            SaturnPresentationDefinition definition=CreatePresentationDefinition(out SaturnAssetManifest manifest,out AudioClip backgroundMusic,out AudioClip voiceWav);
            GameObject audioRoot=new GameObject("Saturn Presentation PlayMode BGM Test");
            try{
                AudioSource backgroundMusicSource=audioRoot.AddComponent<AudioSource>();
                audioRoot.AddComponent<AudioListener>();
                AudioSource voiceSource=audioRoot.AddComponent<AudioSource>();
                SaturnSequenceAudioController controller=audioRoot.AddComponent<SaturnSequenceAudioController>();
                controller.Configure(definition,backgroundMusicSource,voiceSource);

                yield return null;
                controller.BeginNewPlayback(2.0);
                controller.Evaluate(2.0,2.0,true);
                AssertSequenceTimeSynchronized(backgroundMusicSource,2.0);

                yield return null;
                controller.Evaluate(2.0,4.0,true);
                AssertSequenceTimeSynchronized(backgroundMusicSource,4.0);
                Assert.That(controller.BgmResynchronizationCount,Is.GreaterThanOrEqualTo(2));
                Assert.That(controller.MissingAssetCount,Is.EqualTo(0));
            }finally{
                DestroyPresentationTestObjects(audioRoot,definition,manifest,backgroundMusic,voiceWav);
            }
        }

        /// <summary>
        /// Presentation Controllerを有効化、無効化、破棄する処理を反復しても例外・欠損参照が発生しないことを確認します。
        /// </summary>
        [UnityTest,Category("PlayMode")]
        public IEnumerator PresentationController_EnableDisableDestroy_RepeatedlyCompletesWithoutExceptions(){
            for(int iteration=0;iteration<3;iteration++){
                SaturnPresentationDefinition definition=CreatePresentationDefinition(out SaturnAssetManifest manifest,out AudioClip backgroundMusic,out AudioClip voiceWav);
                GameObject presentationRoot=new GameObject($"Saturn Presentation PlayMode Lifecycle Test {iteration}");
                try{
                    AudioSource backgroundMusicSource=presentationRoot.AddComponent<AudioSource>();
                    AudioSource voiceSource=presentationRoot.AddComponent<AudioSource>();
                    presentationRoot.AddComponent<AudioListener>();
                    SaturnCaptionController caption=presentationRoot.AddComponent<SaturnCaptionController>();
                    SaturnSequenceAudioController audio=presentationRoot.AddComponent<SaturnSequenceAudioController>();
                    SaturnPresentationController presentation=presentationRoot.AddComponent<SaturnPresentationController>();
                    audio.Configure(definition,backgroundMusicSource,voiceSource);
                    presentation.Configure(definition,caption,audio);

                    yield return null;
                    presentationRoot.SetActive(false);
                    yield return null;
                    presentationRoot.SetActive(true);
                    presentation.BeginNewPlayback(0.0);
                    yield return null;
                    presentationRoot.SetActive(false);
                    yield return null;
                }finally{
                    DestroyPresentationTestObjects(presentationRoot,definition,manifest,backgroundMusic,voiceWav);
                }

                yield return null;
            }
        }

        private static SaturnPresentationDefinition CreatePresentationDefinition(out SaturnAssetManifest manifest,out AudioClip backgroundMusic,out AudioClip voiceWav){
            backgroundMusic=AudioClip.Create("playmode-background-music",SampleRate*10,1,SampleRate,false);
            voiceWav=AudioClip.Create("playmode-generated-voice",SampleRate,1,SampleRate,false);
            manifest=ScriptableObject.CreateInstance<SaturnAssetManifest>();

            var backgroundMusicEntry=new SaturnAssetManifestEntry();
            backgroundMusicEntry.Configure(BackgroundMusicAssetId,SaturnAssetKind.BackgroundMusic,backgroundMusic,false,"","","","","","");
            var voiceEntry=new SaturnAssetManifestEntry();
            voiceEntry.Configure(VoiceAssetId,SaturnAssetKind.GeneratedVoiceWav,voiceWav,false,"","","","","","");
            manifest.ConfigureEntries(new[]{backgroundMusicEntry,voiceEntry});

            SaturnVoiceCue cue=SaturnVoiceCue.Create(VoiceCueId,1.0,0.5,VoiceAssetId,"PlayMode通信テスト",1.0f);
            SaturnPresentationDefinition definition=ScriptableObject.CreateInstance<SaturnPresentationDefinition>();
            definition.Configure("Saturn Presentation PlayMode Test",null,manifest,BackgroundMusicAssetId,new[]{cue});
            return definition;
        }

        private static void AssertSequenceTimeSynchronized(AudioSource source,double sequenceTime){
            Assert.That(source.isPlaying,Is.True);
            Assert.That(Math.Abs(source.time-sequenceTime),Is.LessThanOrEqualTo(0.05),$"BGM time={source.time:F6}, sequence={sequenceTime:F6}");
        }

        private static void DestroyPresentationTestObjects(GameObject root,SaturnPresentationDefinition definition,SaturnAssetManifest manifest,AudioClip backgroundMusic,AudioClip voiceWav){
            if(root!=null){
                UnityEngine.Object.Destroy(root);
            }

            if(definition!=null){
                UnityEngine.Object.Destroy(definition);
            }

            if(manifest!=null){
                UnityEngine.Object.Destroy(manifest);
            }

            if(backgroundMusic!=null){
                UnityEngine.Object.Destroy(backgroundMusic);
            }

            if(voiceWav!=null){
                UnityEngine.Object.Destroy(voiceWav);
            }
        }
    }
}
