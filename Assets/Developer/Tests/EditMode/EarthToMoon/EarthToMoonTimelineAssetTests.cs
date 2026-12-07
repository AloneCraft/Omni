using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// EarthToMoon の Timeline のアセットが正本であること: 字幕の章はクリップの時刻と章番号から、カメラは焼き込みのクリップの中の時刻から決まる
    /// (クリップを動かすと字幕と動きがその分ずれる。標準のクリップと同じ)。保存したアセットは移す前の章の定義と同じ(移行の正しさ)。
    /// </summary>
    public sealed class EarthToMoonTimelineAssetTests{
        private const string Folder="Assets/Omni/Demos/EarthToMoon/";

        [Test]
        public void SavedCaptionClipsMatchTheChapterDefinition(){
            foreach(string name in new[]{"Journey","LunarGate"}){
                var timeline=AssetDatabase.LoadAssetAtPath<TimelineAsset>(Folder+"Timeline/"+name+".playable");
                var definition=AssetDatabase.LoadAssetAtPath<EarthToMoonDefinition>(Folder+"Configuration/"+name+".asset");
                Assert.That(timeline,Is.Not.Null,name);Assert.That(definition,Is.Not.Null,name);
                var clips=CaptionClips(timeline);
                Assert.That(clips.Count,Is.EqualTo(definition.Shots.Length-1),name);
                for(int i=0;i<clips.Count;i++){
                    Assert.That(clips[i].start,Is.EqualTo(definition.Shots[i].Time).Within(1e-6),name+" "+i);
                    Assert.That(((EarthToMoonPresentationPlayableClip)clips[i].asset).Chapter,Is.EqualTo(definition.ChapterAt(i)),name+" "+i);
                }
            }
        }

        [Test]
        public void MovingACaptionClipMovesTheCaption(){
            var go=new GameObject("captions"){hideFlags=HideFlags.HideAndDontSave};
            var timeline=ScriptableObject.CreateInstance<TimelineAsset>();
            try{
                var playable=go.AddComponent<PlayableDirector>();
                var director=go.AddComponent<EarthToMoonDirector>();
                director.Configure(null,playable,null,null,null,null,null);
                var track=timeline.CreateTrack<EarthToMoonPresentationTrack>(null,"captions");
                TimelineClip first=track.CreateClip<EarthToMoonPresentationPlayableClip>();first.start=0;first.duration=10;((EarthToMoonPresentationPlayableClip)first.asset).Chapter=3;
                TimelineClip second=track.CreateClip<EarthToMoonPresentationPlayableClip>();second.start=10;second.duration=10;((EarthToMoonPresentationPlayableClip)second.asset).Chapter=4;
                playable.playableAsset=timeline;
                Assert.That(director.TryChapterAt(12,out int chapter,out int ordinal),Is.True);
                Assert.That(chapter,Is.EqualTo(4));Assert.That(ordinal,Is.EqualTo(1));
                second.start=15;
                Assert.That(director.TryChapterAt(12,out chapter,out _),Is.True);
                Assert.That(chapter,Is.EqualTo(3),"the second chapter now starts later");
                ((EarthToMoonPresentationPlayableClip)first.asset).Chapter=-1;
                Assert.That(director.TryChapterAt(1,out _,out _),Is.False,"a clip without a chapter shows no caption");
            }finally{
                foreach(var output in timeline.GetOutputTracks()){foreach(var c in output.GetClips()){Object.DestroyImmediate(c.asset);}Object.DestroyImmediate(output);}
                Object.DestroyImmediate(timeline);Object.DestroyImmediate(go);
            }
        }

        // 最後の字幕のクリップが終わった時刻(タイムラインの終わり)から、章の最後(章 10「自由に観察」)を出す。本編と月側確認区間の両方。
        [Test]
        public void TheFinalChapterStartsWhenTheLastCaptionClipEnds(){
            foreach(string name in new[]{"Journey","LunarGate"}){
                var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(Folder+"Timeline/"+name+".playable");
                Assert.That(asset,Is.Not.Null,name);
                var clips=CaptionClips(asset);
                TimelineClip last=clips[clips.Count-1];
                double end=last.start+last.duration;
                var go=new GameObject("final-chapter"){hideFlags=HideFlags.HideAndDontSave};
                try{
                    var playable=go.AddComponent<PlayableDirector>();
                    var director=go.AddComponent<EarthToMoonDirector>();
                    director.Configure(null,playable,null,null,null,null,null);
                    playable.playableAsset=asset;
                    Assert.That(director.TryChapterAt(end-0.01,out int chapter,out _),Is.True,name);
                    Assert.That(chapter,Is.EqualTo(((EarthToMoonPresentationPlayableClip)last.asset).Chapter),name+" just before the end");
                    Assert.That(director.TryChapterAt(end,out chapter,out int ordinal),Is.True,name);
                    Assert.That(chapter,Is.EqualTo(EarthToMoonRideModel.Titles.Length-1),name+" at the end");
                    Assert.That(ordinal,Is.EqualTo(clips.Count),name+" the chapter after the last caption clip");
                }finally{
                    Object.DestroyImmediate(go);
                }
            }
        }

        // 0 秒で x = 0 m、1 秒で x = 10 m の焼き込みを、5 秒から始まるクリップに置くと、5.5 秒で x = 5 m(クリップの中の時刻で読む)。
        [Test]
        public void MovingThePoseBakeClipShiftsTheMotion(){
            var go=new GameObject("posebake"){hideFlags=HideFlags.HideAndDontSave};
            var timeline=ScriptableObject.CreateInstance<TimelineAsset>();
            var bake=ScriptableObject.CreateInstance<L.PoseBake>();
            try{
                var channel=L.PoseBakeChannel.CreateForBake("Camera",L.PoseBakeChannelKind.CameraPose,2);
                for(int i=0;i<2;i++){
                    channel.WritePosition(i,new L.Position3(new L.Vector3(EarthToMoonMath.Number(10*i),EarthToMoonMath.Number(0),EarthToMoonMath.Number(0))));
                    channel.WriteRotation(i,L.Quaternion.Identity);
                }
                bake.SetData("","","","test",0,1,2,new[]{"Camera"},new[]{channel});
                var track=timeline.CreateTrack<L.PoseBakeTrack>(null,"camera");track.ChannelTargetPath="Camera";
                TimelineClip clip=track.CreateClip<L.PoseBakeClip>();clip.start=5;clip.duration=1;
                ((L.PoseBakeClip)clip.asset).Bake=bake;((L.PoseBakeClip)clip.asset).ChannelTargetPath="Camera";

                Assert.That(L.PoseBakeTrack.TrySamplePose(timeline,"Camera",5.5,null,null,null,out L.Position3 position,out _,out var rejection),Is.True,rejection.ToString());
                Assert.That(EarthToMoonMath.Read(position.Value.X),Is.EqualTo(5).Within(1e-9));
                Assert.That(L.PoseBakeTrack.TrySamplePose(timeline,"Camera",4,null,null,null,out _,out _,out _),Is.False,"no clip at 4 s");

                // 再生(ミキサー)も同じ時刻の対応。
                var playable=go.AddComponent<PlayableDirector>();var target=go.AddComponent<L.Transform>();
                playable.playableAsset=timeline;playable.SetGenericBinding(track,target);
                playable.RebuildGraph();playable.time=5.5;playable.Evaluate();
                Assert.That(EarthToMoonMath.Read(target.LocalPosition.X),Is.EqualTo(5).Within(1e-6));
                playable.Stop();
            }finally{
                foreach(var output in timeline.GetOutputTracks()){foreach(var c in output.GetClips()){Object.DestroyImmediate(c.asset);}Object.DestroyImmediate(output);}
                Object.DestroyImmediate(timeline);Object.DestroyImmediate(bake);Object.DestroyImmediate(go);
            }
        }

        private static List<TimelineClip> CaptionClips(TimelineAsset timeline){
            var clips=new List<TimelineClip>();
            foreach(var output in timeline.GetOutputTracks()){if(output is EarthToMoonPresentationTrack){clips.AddRange(output.GetClips());}}
            clips.Sort((a,b)=>a.start.CompareTo(b.start));
            return clips;
        }
    }
}
