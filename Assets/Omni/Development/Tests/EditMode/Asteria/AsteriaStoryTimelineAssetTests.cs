using System.IO;
using NUnit.Framework;
using Omni.Asteria.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Timeline;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 物語の Timeline のアセットがショットの並びの正本であること。保存したアセットは既定の表と同じ(移行の正しさ)、クリップを動かすとショットの時刻が変わる、
    /// 不正な並びは使わない、Asteria.unity が保存したアセットを監督クラスと PlayableDirector で使う。
    /// </summary>
    public sealed class AsteriaStoryTimelineAssetTests{
        // 並びは静的な状態なので、各テストの後に既定の表へ戻す。
        [TearDown]public void RestoreDefaults(){Assert.That(AsteriaStoryTimeline.TryUse(AsteriaStoryTimeline.Defaults(),out string error),Is.True,error);}

        [Test]
        public void TheSavedAssetMatchesTheDefaultShots(){
            var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(AsteriaStoryTimelineAuthoring.AssetPath);
            Assert.That(asset,Is.Not.Null);
            Assert.That(AsteriaStoryShotTrack.TryRead(asset,out AsteriaStoryShot[] saved,out string error),Is.True,error);
            AsteriaStoryShot[] defaults=AsteriaStoryTimeline.Defaults();
            Assert.That(saved.Length,Is.EqualTo(defaults.Length));
            for(int i=0;i<defaults.Length;i++){
                AsteriaStoryShot a=saved[i],b=defaults[i];string n=b.Name;
                Assert.That(a.Name,Is.EqualTo(b.Name));
                Assert.That(a.Start,Is.EqualTo(b.Start).Within(1e-9),n);Assert.That(a.End,Is.EqualTo(b.End).Within(1e-9),n);
                AssertPoint(a.CameraFrom,b.CameraFrom,n);AssertPoint(a.CameraTo,b.CameraTo,n);AssertPoint(a.TargetFrom,b.TargetFrom,n);AssertPoint(a.TargetTo,b.TargetTo,n);
                Assert.That(a.Fov,Is.EqualTo(b.Fov),n);Assert.That(a.FovTo,Is.EqualTo(b.FovTo),n);Assert.That(a.FovStart,Is.EqualTo(b.FovStart),n);
                Assert.That(a.Sun,Is.EqualTo(b.Sun),n);Assert.That(a.Lander,Is.EqualTo(b.Lander),n);
                Assert.That(a.AngularPan,Is.EqualTo(b.AngularPan),n);Assert.That(a.PanStart,Is.EqualTo(b.PanStart),n);Assert.That(a.PanEnd,Is.EqualTo(b.PanEnd),n);
                Assert.That(a.MoveStart,Is.EqualTo(b.MoveStart),n);Assert.That(a.MoveEnd,Is.EqualTo(b.MoveEnd),n);
            }
        }

        [Test]
        public void MovingAClipMovesTheShot(){
            var timeline=ScriptableObject.CreateInstance<TimelineAsset>();
            try{
                var track=timeline.CreateTrack<AsteriaStoryShotTrack>(null,"shots");
                AsteriaStoryShot[] defaults=AsteriaStoryTimeline.Defaults();
                TimelineClip first=track.CreateClip<AsteriaStoryShotClip>();first.start=0;first.duration=10;((AsteriaStoryShotClip)first.asset).Shot=defaults[0].Clone();
                TimelineClip second=track.CreateClip<AsteriaStoryShotClip>();second.start=10;second.duration=10;((AsteriaStoryShotClip)second.asset).Shot=defaults[1].Clone();
                second.start=14;
                Assert.That(AsteriaStoryShotTrack.TryRead(timeline,out AsteriaStoryShot[] shots,out string error),Is.True,error);
                Assert.That(AsteriaStoryTimeline.TryUse(shots,out error),Is.True,error);
                Assert.That(AsteriaStoryTimeline.ShotAt(12,out double fraction).Name,Is.EqualTo(defaults[0].Name),"the gap keeps the previous shot");
                Assert.That(fraction,Is.EqualTo(1));
                Assert.That(AsteriaStoryTimeline.ShotAt(19,out fraction).Name,Is.EqualTo(defaults[1].Name));
                Assert.That(fraction,Is.EqualTo(0.5).Within(1e-12));
                Assert.That(AsteriaStoryTimeline.Duration,Is.EqualTo(24));

                // Clip In と速さは、ショットのクリップが受け付けない(ClipCaps.None。Timeline が設定させない)。重なりは読み出しが外す。
                second.start=5;
                Assert.That(AsteriaStoryShotTrack.TryRead(timeline,out _,out error),Is.False,"overlapping shots");
                StringAssert.Contains("starts before",error);
            }finally{
                foreach(var output in timeline.GetOutputTracks()){foreach(var c in output.GetClips()){Object.DestroyImmediate(c.asset);}Object.DestroyImmediate(output);}
                Object.DestroyImmediate(timeline);
            }
        }

        [Test]
        public void TheSceneUsesTheSavedAsset(){
            string guid=AssetDatabase.AssetPathToGUID(AsteriaStoryTimelineAuthoring.AssetPath);
            Assert.That(guid,Is.Not.Empty);
            string text=File.ReadAllText(AsteriaSceneBuilder.ScenePath);
            string reference="{fileID: 11400000, guid: "+guid+", type: 2}";
            StringAssert.Contains("m_StoryTimeline: "+reference,text,"the story director reads the shots from the saved timeline");
            StringAssert.Contains("m_PlayableAsset: "+reference,text,"the PlayableDirector shows the saved timeline");
        }

        private static void AssertPoint(AsteriaStoryPoint a,AsteriaStoryPoint b,string name){
            Assert.That(a.Kind,Is.EqualTo(b.Kind),name);Assert.That(a.Index,Is.EqualTo(b.Index),name);
            Assert.That(a.A,Is.EqualTo(b.A),name);Assert.That(a.B,Is.EqualTo(b.B),name);Assert.That(a.C,Is.EqualTo(b.C),name);
        }
    }
}
