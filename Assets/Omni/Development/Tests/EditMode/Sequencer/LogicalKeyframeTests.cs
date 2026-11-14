using System.Collections.Generic;
using NUnit.Framework;
using Omni.Sequencer.Path;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Sequencer.Tests{
    /// <summary>
    /// double のキーのクリップ: 時刻と値の両方がアセットにあり(正本)、クリップを動かす・Clip In・速さで、標準のクリップと同じく再生の時刻が変わる。
    /// 不正なアセットは理由を返して止まる(コードの値へ戻らない)。
    /// </summary>
    public sealed class LogicalKeyframeTests{
        private static LogicalKeyframeClip Clip(params LogicalKeyframe[] keys){
            var clip=ScriptableObject.CreateInstance<LogicalKeyframeClip>();
            clip.SetKeys(new[]{"a","b"},keys);
            return clip;
        }
        private static LogicalKeyframe Key(double time,double a,double b,string label="")=>new LogicalKeyframe(time,label,a,b);

        [Test]public void KeyTimesFollowTheClipStartClipInAndSpeed(){
            var clip=Clip(Key(0,1,2,"p"),Key(2,3,4,"q"),Key(5,5,6,"r"));
            try{
                Assert.That(clip.duration,Is.EqualTo(5),"the default length is the last key, like an Animation clip");
                Assert.That(LogicalKeyframeSequence.TryRead(clip,10,0,1,5,out var plain,out string error),Is.True,error);
                Assert.That(plain.Times,Is.EqualTo(new[]{10.0,12.0,15.0}));
                Assert.That(plain.Labels,Is.EqualTo(new[]{"p","q","r"}));
                Assert.That(plain.Values[1],Is.EqualTo(new[]{3.0,4.0}));
                Assert.That(plain.ChannelIndex("b"),Is.EqualTo(1));Assert.That(plain.ChannelIndex("x"),Is.EqualTo(-1));
                Assert.That(LogicalKeyframeSequence.TryRead(clip,10,0,2,2.5,out var fast,out error),Is.True,error);
                Assert.That(fast.Times,Is.EqualTo(new[]{10.0,11.0,12.5}),"speed 2 halves the time between keys");
                Assert.That(LogicalKeyframeSequence.TryRead(clip,10,2,1,3,out _,out error),Is.False,"a key before Clip In is outside the clip");
                StringAssert.Contains("outside",error);
            }finally{Object.DestroyImmediate(clip);}
        }

        [Test]public void InvalidKeysFailClosed(){
            var cases=new[]{
                Clip(Key(0,1,2)),
                Clip(Key(0,1,2),Key(0,3,4)),
                Clip(Key(0,1,2),new LogicalKeyframe(1,"",1)),
                Clip(Key(0,1,2),Key(1,double.NaN,4)),
            };
            try{
                foreach(var clip in cases){Assert.That(LogicalKeyframeSequence.TryRead(clip,0,0,1,5,out _,out string error),Is.False);Assert.That(error,Is.Not.Empty);}
                Assert.That(LogicalKeyframeSequence.TryRead(cases[0],0,0,1,0,out _,out _),Is.False,"a clip of zero length");
                Assert.That(LogicalKeyframeSequence.TryRead(null,0,0,1,1,out _,out _),Is.False);
            }finally{foreach(var clip in cases){Object.DestroyImmediate(clip);}}
        }

        [Test]public void TheTimelineAssetIsTheSourceOfTimes(){
            var asset=ScriptableObject.CreateInstance<TimelineAsset>();
            try{
                Assert.That(LogicalKeyframeSequence.TryRead(asset,out _,out string error),Is.False);StringAssert.Contains("no Logical keyframe track",error);
                var track=asset.CreateTrack<LogicalKeyframeTrack>(null,"keys");
                var timelineClip=track.CreateClip<LogicalKeyframeClip>();
                ((LogicalKeyframeClip)timelineClip.asset).SetKeys(new[]{"a","b"},new[]{Key(0,1,2),Key(4,3,4)});
                timelineClip.start=0;timelineClip.duration=4;
                Assert.That(LogicalKeyframeSequence.TryRead(asset,out var before,out error),Is.True,error);
                Assert.That(before.Times,Is.EqualTo(new[]{0.0,4.0}));
                timelineClip.start=10;
                Assert.That(LogicalKeyframeSequence.TryRead(asset,out var moved,out error),Is.True,error);
                Assert.That(moved.Times,Is.EqualTo(new[]{10.0,14.0}),"moving the clip moves every key");
                track.CreateClip<LogicalKeyframeClip>();
                Assert.That(LogicalKeyframeSequence.TryRead(asset,out _,out error),Is.False);StringAssert.Contains("more than one clip",error);
            }finally{
                foreach(var output in asset.GetOutputTracks()){foreach(var c in output.GetClips()){Object.DestroyImmediate(c.asset);}Object.DestroyImmediate(output);}
                Object.DestroyImmediate(asset);
            }
        }

        [Test]public void ClipsAreReadFromTheAssetInStartOrderAndOverlapsFail(){
            var asset=ScriptableObject.CreateInstance<TimelineAsset>();
            try{
                var track=asset.CreateTrack<LogicalTimelineTrack>(null,"logical");
                void Add(string id,double start,double duration){var c=track.CreateClip<LogicalTimelineClip>();c.start=start;c.duration=duration;((LogicalTimelineClip)c.asset).ClipId=id;}
                Add("b",3,2);Add("a",0,3);
                Assert.That(LogicalTimelineDriver.TryReadClips(asset,out var clips,out string error),Is.True,error);
                Assert.That(clips.Count,Is.EqualTo(2));Assert.That(clips[0].ClipId,Is.EqualTo("a"));Assert.That(clips[1].Start,Is.EqualTo(3));
                Add("c",4,1);
                Assert.That(LogicalTimelineDriver.TryReadClips(asset,out _,out error),Is.False);StringAssert.Contains("overlap",error);
            }finally{
                foreach(var output in asset.GetOutputTracks()){foreach(var c in output.GetClips()){Object.DestroyImmediate(c.asset);}Object.DestroyImmediate(output);}
                Object.DestroyImmediate(asset);
            }
        }
    }

    /// <summary>プレビュー(スクラブ)で書き換える値を、トラックが結び先から集める(標準のトラックと同じく、プレビューの後に元へ戻すため)。</summary>
    public sealed class LogicalTimelinePreviewTests{
        private sealed class Collector:IPropertyCollector{
            public readonly List<Component> Components=new List<Component>();
            public void PushActiveGameObject(GameObject gameObject){}
            public void PopActiveGameObject(){}
            public void AddFromClip(AnimationClip clip){}
            public void AddFromClips(IEnumerable<AnimationClip> clips){}
            public void AddFromName<T>(string name) where T:Component{}
            public void AddFromName(string name){}
            public void AddFromClip(GameObject obj,AnimationClip clip){}
            public void AddFromClips(GameObject obj,IEnumerable<AnimationClip> clips){}
            public void AddFromName<T>(GameObject obj,string name) where T:Component{}
            public void AddFromName(GameObject obj,string name){}
            public void AddFromName(Component component,string name){}
            public void AddFromComponent(GameObject obj,Component component){this.Components.Add(component);}
            public void AddObjectProperties(Object obj,AnimationClip clip){}
        }

        private sealed class PreviewSink:MonoBehaviour,ILogicalKeyframeSink,ILogicalTimelineSink,ILogicalTimelinePreview{
            public int Presented;
            public void PresentKeyframes(double sequenceSeconds){this.Presented++;}
            public void PresentNoKeyframes(double sequenceSeconds){this.Presented++;}
            public void Present(in LogicalTimelineSample sample){this.Presented++;}
            public void PresentNone(double sequenceSeconds){this.Presented++;}
            public void GatherPreviewProperties(PlayableDirector director,IPropertyCollector driver){driver.AddFromComponent(this.gameObject,this.transform);}
            public int Ended;
            public void EndPreview(){this.Ended++;}
        }

        // Edit Mode でプレビューを終える(Timeline ウィンドウと同じく Stop の後に ProcessPendingGraphChanges でグラフを壊す)と、
        // 結び先に終わりを知らせる(Scene に無い状態を受け手が戻すため)。Stop だけではグラフは後で壊れる。
        [Test]public void DestroyingTheEditModeGraphEndsThePreview(){
            var go=new GameObject("preview-end"){hideFlags=HideFlags.HideAndDontSave};
            var asset=ScriptableObject.CreateInstance<TimelineAsset>();
            try{
                var director=go.AddComponent<PlayableDirector>();var sink=go.AddComponent<PreviewSink>();
                var logical=LogicalTimelineDriver.AddClips(asset,new[]{new LogicalTimelineClipSpec("a",0,1)});
                var keyframes=asset.CreateTrack<LogicalKeyframeTrack>(null,"keys");
                var clip=keyframes.CreateClip<LogicalKeyframeClip>();
                ((LogicalKeyframeClip)clip.asset).SetKeys(new[]{"x"},new[]{new LogicalKeyframe(0,"a",0),new LogicalKeyframe(1,"b",1)});
                clip.start=0;clip.duration=1;
                director.playableAsset=asset;director.SetGenericBinding(logical,sink);director.SetGenericBinding(keyframes,sink);
                director.RebuildGraph();director.time=0.5;director.Evaluate();
                Assert.That(sink.Presented,Is.EqualTo(2),"both mixers evaluated the bound sink");
                Assert.That(sink.Ended,Is.EqualTo(0));
                // ProcessPendingGraphChanges は Timeline の Editor だけに公開されているので、リフレクションで呼ぶ。
                var process=typeof(PlayableDirector).GetMethod("ProcessPendingGraphChanges",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
                Assert.That(process,Is.Not.Null,"PlayableDirector.ProcessPendingGraphChanges");
                director.Stop();process.Invoke(director,null);
                Assert.That(sink.Ended,Is.EqualTo(2),"both mixers report the end of the preview");
            }finally{
                foreach(var output in asset.GetOutputTracks()){foreach(var c in output.GetClips()){Object.DestroyImmediate(c.asset);}Object.DestroyImmediate(output);}
                Object.DestroyImmediate(asset);Object.DestroyImmediate(go);
            }
        }

        [Test]public void TracksAskTheBoundSinkWhatPreviewChanges(){
            var go=new GameObject("preview"){hideFlags=HideFlags.HideAndDontSave};
            var asset=ScriptableObject.CreateInstance<TimelineAsset>();
            try{
                var director=go.AddComponent<PlayableDirector>();var sink=go.AddComponent<PreviewSink>();
                var keyframes=asset.CreateTrack<LogicalKeyframeTrack>(null,"keys");var logical=asset.CreateTrack<LogicalTimelineTrack>(null,"logical");
                director.playableAsset=asset;director.SetGenericBinding(keyframes,sink);director.SetGenericBinding(logical,sink);
                var collector=new Collector();
                keyframes.GatherProperties(director,collector);
                logical.GatherProperties(director,collector);
                Assert.That(collector.Components,Is.EqualTo(new Component[]{go.transform,go.transform}));
                var unbound=new Collector();director.ClearGenericBinding(keyframes);keyframes.GatherProperties(director,unbound);
                Assert.That(unbound.Components,Is.Empty,"nothing to restore without a preview sink");
            }finally{
                foreach(var output in asset.GetOutputTracks()){Object.DestroyImmediate(output);}
                Object.DestroyImmediate(asset);Object.DestroyImmediate(go);
            }
        }

        [Test]public void PoseBakeTracksRegisterTheLogicalTransformAndTheUnityTransform(){
            var go=new GameObject("pose"){hideFlags=HideFlags.HideAndDontSave};
            var asset=ScriptableObject.CreateInstance<TimelineAsset>();
            try{
                var director=go.AddComponent<PlayableDirector>();var logical=go.AddComponent<Omni.Logical.Transform>();
                var track=asset.CreateTrack<Omni.Logical.PoseBakeTrack>(null,"pose");
                director.playableAsset=asset;director.SetGenericBinding(track,logical);
                var collector=new Collector();
                track.GatherProperties(director,collector);
                Assert.That(collector.Components,Is.EquivalentTo(new Component[]{logical,go.transform}));
            }finally{
                foreach(var output in asset.GetOutputTracks()){Object.DestroyImmediate(output);}
                Object.DestroyImmediate(asset);Object.DestroyImmediate(go);
            }
        }
    }
}
