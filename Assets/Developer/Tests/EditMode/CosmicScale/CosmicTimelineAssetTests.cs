using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using Omni.Sequencer.Path;
using UnityEditor;
using UnityEngine.Timeline;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicScale・CosmicEvents・CosmicHierarchy の自動再生の Timeline のアセットが、クリップの並びの正本であること。
    /// 保存したアセットが移す前のコードの並びと同じ(移行の正しさ)、クリップを動かすと再生の時刻がその分ずれる、並びが不正なら使わない、
    /// 3 つの Scene が保存したアセットを PlayableDirector と監督クラスで使う。
    /// </summary>
    public sealed class CosmicTimelineAssetTests{
        private const string Folder="Assets/Omni/Demos/CosmicScale/Timeline/";
        private static readonly (string asset,string scene,Func<List<LogicalTimelineClipSpec>> defaults)[] s_Timelines={
            (Folder+"CosmicScaleAutoplay.playable",CosmicScaleSceneBuilder.ScenePath,CosmicScaleTimeline.Clips),
            (Folder+"CosmicEventsAutoplay.playable",CosmicEventsSceneBuilder.ScenePath,CosmicEventsTimeline.Clips),
            (Folder+"CosmicHierarchyAutoplay.playable",CosmicHierarchySceneBuilder.ScenePath,CosmicHierarchyTimeline.Clips),
        };

        // 各テストの後に既定の並びへ戻す(並びは静的な状態なので、他のテストへ持ち越さない)。
        [TearDown]public void RestoreDefaults(){
            Assert.That(CosmicScaleTimeline.TryUse(CosmicScaleTimeline.Clips(),out string error),Is.True,error);
            Assert.That(CosmicEventsTimeline.TryUse(CosmicEventsTimeline.Clips(),out error),Is.True,error);
            Assert.That(CosmicHierarchyTimeline.TryUse(CosmicHierarchyTimeline.Clips(),out error),Is.True,error);
        }

        [Test]public void TheSavedAssetsMatchTheDefaultClips(){
            foreach(var (path,_,defaults) in s_Timelines){
                var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
                Assert.That(asset,Is.Not.Null,path);
                Assert.That(LogicalTimelineDriver.TryReadClips(asset,out var saved,out string error),Is.True,path+": "+error);
                var expected=defaults();
                Assert.That(saved.Count,Is.EqualTo(expected.Count),path);
                for(int i=0;i<expected.Count;i++){
                    Assert.That(saved[i].ClipId,Is.EqualTo(expected[i].ClipId),path);
                    Assert.That(saved[i].Start,Is.EqualTo(expected[i].Start).Within(1e-6),path+" "+expected[i].ClipId);
                    Assert.That(saved[i].Duration,Is.EqualTo(expected[i].Duration).Within(1e-6),path+" "+expected[i].ClipId);
                }
            }
        }

        [Test]public void TheScenesPlayTheSavedAssets(){
            foreach(var (path,scene,_) in s_Timelines){
                string guid=AssetDatabase.AssetPathToGUID(path);
                Assert.That(guid,Is.Not.Empty,path);
                string text=File.ReadAllText(scene);
                string reference="{fileID: 11400000, guid: "+guid+", type: 2}";
                StringAssert.Contains("m_PlayableAsset: "+reference,text,scene+": the PlayableDirector plays the saved timeline");
                StringAssert.Contains("m_AutoplayTimeline: "+reference,text,scene+": the director reads the clip layout from the saved timeline");
            }
        }

        // 始めの静止を 5 秒長くすると(後ろのクリップを全て 5 秒ずらす)、同じ再生位置の時刻が 5 秒ずれる。
        private static List<LogicalTimelineClipSpec> Shifted(List<LogicalTimelineClipSpec> clips,double seconds){
            var shifted=new List<LogicalTimelineClipSpec>(clips.Count);
            foreach(var clip in clips){
                bool first=clip.Start==0;
                shifted.Add(new LogicalTimelineClipSpec(clip.ClipId,first?0:clip.Start+seconds,first?clip.Duration+seconds:clip.Duration));
            }
            return shifted;
        }

        [Test]public void MovingTheClipsMovesThePlayback(){
            double before=CosmicScaleTimeline.SecondsAt(12.5),beforeDuration=CosmicScaleTimeline.Duration;
            Assert.That(CosmicScaleTimeline.TryUse(Shifted(CosmicScaleTimeline.Clips(),5),out string error),Is.True,error);
            Assert.That(CosmicScaleTimeline.SecondsAt(12.5),Is.EqualTo(before+5).Within(1e-9));
            Assert.That(CosmicScaleTimeline.UAtSeconds(before+5),Is.EqualTo(12.5).Within(1e-9));
            Assert.That(CosmicScaleTimeline.Duration,Is.EqualTo(beforeDuration+5).Within(1e-9));

            double position=CosmicEventsScript.SceneStart(2)+1.25;
            before=CosmicEventsTimeline.SecondsAt(position);
            Assert.That(CosmicEventsTimeline.TryUse(Shifted(CosmicEventsTimeline.Clips(),5),out error),Is.True,error);
            Assert.That(CosmicEventsTimeline.SecondsAt(position),Is.EqualTo(before+5).Within(1e-9));
            Assert.That(CosmicEventsTimeline.PositionAtSeconds(before+5),Is.EqualTo(position).Within(1e-9));

            before=CosmicHierarchyTimeline.SecondsAtU(7.25);double plunge=CosmicHierarchyTimeline.PlungeStart;
            Assert.That(CosmicHierarchyTimeline.TryUse(Shifted(CosmicHierarchyTimeline.Clips(),5),out error),Is.True,error);
            Assert.That(CosmicHierarchyTimeline.SecondsAtU(7.25),Is.EqualTo(before+5).Within(1e-9));
            Assert.That(CosmicHierarchyTimeline.PlungeStart,Is.EqualTo(plunge+5).Within(1e-9));
            CosmicHierarchyTimeline.Evaluate(before+5,out double u,out _,out _);
            Assert.That(u,Is.EqualTo(7.25).Within(1e-9));
        }

        // 場面のクリップを場面より長くすると、伸ばした分は場面の最後の姿で止まり、次の場面はその分遅れて始まる(標準の Animation クリップと同じ)。
        [Test]public void ALongerSceneClipHoldsTheLastPose(){
            var clips=CosmicEventsTimeline.Clips();
            var longer=new List<LogicalTimelineClipSpec>(clips.Count);
            string first=CosmicEventsTimeline.SceneId(0);
            double extra=4;
            foreach(var clip in clips){
                if(clip.ClipId==first){longer.Add(new LogicalTimelineClipSpec(clip.ClipId,clip.Start,clip.Duration+extra));}
                else if(clip.Start>0){longer.Add(new LogicalTimelineClipSpec(clip.ClipId,clip.Start+(clip.ClipId==first?0:extra),clip.Duration));}
                else{longer.Add(clip);}
            }
            Assert.That(CosmicEventsTimeline.TryUse(longer,out string error),Is.True,error);
            double sceneEnd=CosmicEventsScript.Scenes[0].Seconds;
            double start=CosmicEventsTimeline.PlaybackStart;
            Assert.That(CosmicEventsTimeline.PositionAtSeconds(start+sceneEnd+extra*0.5),Is.EqualTo(sceneEnd).Within(1e-9),"held at the end of the first scene");
            Assert.That(CosmicEventsTimeline.PositionAtSeconds(start+sceneEnd+extra+0.5),Is.EqualTo(CosmicEventsScript.SceneStart(1)+0.5).Within(1e-9),"the next scene starts later");
        }

        // 並びが不正(クリップが足りない・知らない識別子・順が逆)なら使わず、今の並びのまま。
        [Test]public void InvalidLayoutsAreRejectedAndKeepTheCurrentLayout(){
            double before=CosmicScaleTimeline.Duration;
            var clips=CosmicScaleTimeline.Clips();clips.RemoveAt(3);
            Assert.That(CosmicScaleTimeline.TryUse(clips,out string error),Is.False);StringAssert.Contains("segment:2",error);
            Assert.That(CosmicScaleTimeline.Duration,Is.EqualTo(before));

            var events=CosmicEventsTimeline.Clips();events.Add(new LogicalTimelineClipSpec("scene:unknown",1000,1));
            Assert.That(CosmicEventsTimeline.TryUse(events,out error),Is.False);StringAssert.Contains("Unknown",error);

            var hierarchy=CosmicHierarchyTimeline.Clips();
            var swapped=new List<LogicalTimelineClipSpec>{hierarchy[0],hierarchy[1],
                new LogicalTimelineClipSpec(CosmicHierarchyTimeline.PlungeId,hierarchy[2].Start,hierarchy[3].Duration),
                new LogicalTimelineClipSpec(CosmicHierarchyTimeline.HoldId,hierarchy[2].Start+hierarchy[3].Duration,hierarchy[2].Duration),hierarchy[4]};
            Assert.That(CosmicHierarchyTimeline.TryUse(swapped,out error),Is.False,"the plunge before the hold");
        }
    }
}
