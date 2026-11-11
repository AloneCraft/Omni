using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Sequencer.Path{
    /// <summary>Timeline に並べるクリップ1本の指定。</summary>
    public readonly struct LogicalTimelineClipSpec{
        public readonly string ClipId;
        public readonly double Start,Duration;
        public LogicalTimelineClipSpec(string clipId,double start,double duration){
            if(string.IsNullOrEmpty(clipId))throw new ArgumentException("Clip id is required.",nameof(clipId));
            if(!double.IsFinite(start)||start<0)throw new ArgumentOutOfRangeException(nameof(start));
            if(!double.IsFinite(duration)||duration<=0)throw new ArgumentOutOfRangeException(nameof(duration));
            this.ClipId=clipId;this.Start=start;this.Duration=duration;
        }
    }

    /// <summary>
    /// <see cref="LogicalTimelineClock"/> の時刻で <c>PlayableDirector</c> を評価する。
    /// Director は手動更新にし、Timeline 自身の時計では進めない(進める量はゲートが決めるため)。
    /// 単発の移動のために、実行時に1本の Timeline を組むこともできる。
    /// </summary>
    public sealed class LogicalTimelineDriver{
        private readonly PlayableDirector m_Director;
        // Create が実行時に作ったアセット(破棄の対象)。既存のアセットを渡したときは null。
        private TimelineAsset m_OwnedAsset;

        /// <summary>既存の Director(アセットとバインドは設定済み)を手動更新で使う。</summary>
        public LogicalTimelineDriver(PlayableDirector director){
            this.m_Director=director!=null?director:throw new ArgumentNullException(nameof(director));
            director.timeUpdateMode=DirectorUpdateMode.Manual;
            director.extrapolationMode=DirectorWrapMode.None;
            director.playOnAwake=false;
        }

        public PlayableDirector Director=>this.m_Director;
        /// <summary>Timeline 全体の長さ(秒)。</summary>
        public double Duration=>this.m_Director.duration;

        /// <summary>
        /// 実行時に Timeline を組んで <paramref name="director"/> へ設定し、<paramref name="sink"/> をトラックへ結ぶ。
        /// 作ったアセットは保存しない(Scene・プロジェクトへ残さない)。
        /// </summary>
        public static LogicalTimelineDriver Create(PlayableDirector director,MonoBehaviour sink,IReadOnlyList<LogicalTimelineClipSpec> clips,string name="Logical Timeline"){
            if(director==null)throw new ArgumentNullException(nameof(director));
            if(sink==null)throw new ArgumentNullException(nameof(sink));
            if(!(sink is ILogicalTimelineSink))throw new ArgumentException("The sink must implement ILogicalTimelineSink.",nameof(sink));
            return Build(director,sink,clips,name);
        }

        /// <summary>
        /// MonoBehaviour ではない受け手を、Director と同じ GameObject の <see cref="LogicalTimelineSinkRelay"/> 経由で結ぶ。
        /// 中継は無ければ足し、Scene へ保存しない。
        /// </summary>
        public static LogicalTimelineDriver Create(PlayableDirector director,ILogicalTimelineSink sink,IReadOnlyList<LogicalTimelineClipSpec> clips,string name="Logical Timeline"){
            if(director==null)throw new ArgumentNullException(nameof(director));
            if(sink==null)throw new ArgumentNullException(nameof(sink));
            if(sink is MonoBehaviour behaviour)return Create(director,behaviour,clips,name);
            if(!director.TryGetComponent(out LogicalTimelineSinkRelay relay)){
                relay=director.gameObject.AddComponent<LogicalTimelineSinkRelay>();relay.hideFlags=HideFlags.DontSave;
            }
            relay.Target=sink;
            return Build(director,relay,clips,name);
        }

        private static LogicalTimelineDriver Build(PlayableDirector director,MonoBehaviour sink,IReadOnlyList<LogicalTimelineClipSpec> clips,string name){
            if(clips==null||clips.Count==0)throw new ArgumentException("At least one clip is required.",nameof(clips));
            var asset=ScriptableObject.CreateInstance<TimelineAsset>();
            asset.name=name;asset.hideFlags=HideFlags.DontSave;
            var track=asset.CreateTrack<LogicalTimelineTrack>(null,"Logical");
            foreach(var spec in clips){
                var clip=track.CreateClip<LogicalTimelineClip>();
                clip.start=spec.Start;clip.duration=spec.Duration;clip.displayName=spec.ClipId;
                ((LogicalTimelineClip)clip.asset).ClipId=spec.ClipId;
                clip.asset.hideFlags=HideFlags.DontSave;
            }
            director.playableAsset=asset;
            director.SetGenericBinding(track,sink);
            var driver=new LogicalTimelineDriver(director){m_OwnedAsset=asset};
            director.RebuildGraph();
            return driver;
        }

        /// <summary>
        /// <see cref="Create(PlayableDirector,MonoBehaviour,IReadOnlyList{LogicalTimelineClipSpec},string)"/> が作った Timeline を破棄する(単発の移動の後)。
        /// Director がまだそのアセットを再生していれば外す。既存のアセットを渡した Driver では何もしない。
        /// </summary>
        public void Release(){
            var asset=this.m_OwnedAsset;this.m_OwnedAsset=null;
            if(asset==null)return;
            if(this.m_Director!=null&&this.m_Director.playableAsset==asset){this.m_Director.playableAsset=null;}
            foreach(var track in asset.GetOutputTracks()){
                foreach(var clip in track.GetClips())if(clip.asset!=null)DestroyObject(clip.asset);
                DestroyObject(track);
            }
            DestroyObject(asset);
        }
        private static void DestroyObject(UnityEngine.Object value){if(Application.isPlaying)UnityEngine.Object.Destroy(value);else UnityEngine.Object.DestroyImmediate(value);}

        /// <summary>
        /// 再生位置 <paramref name="seconds"/> で評価する。終わりの時刻ちょうどでも最後のクリップを評価するよう、
        /// 長さの直前へ収める(Timeline のクリップは終わりの時刻を含まない)。
        /// </summary>
        public void Evaluate(double seconds){
            if(!double.IsFinite(seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            // 同じ Director を別の移動の Timeline が使った後でも、この Driver が作ったアセットで評価する(バインドはトラックごとに Director が覚えている)。
            if(this.m_OwnedAsset!=null&&this.m_Director.playableAsset!=this.m_OwnedAsset){this.m_Director.playableAsset=this.m_OwnedAsset;this.m_Director.RebuildGraph();}
            double duration=this.m_Director.duration;
            double clamped=duration>0?Math.Clamp(seconds,0,duration-Math.Max(1e-9,duration*1e-12)):0;
            if(!this.m_Director.playableGraph.IsValid())this.m_Director.RebuildGraph();
            this.m_Director.time=clamped;
            this.m_Director.Evaluate();
        }

        /// <summary>時計の今の時刻で評価する。</summary>
        public void Evaluate(LogicalTimelineClock clock){
            if(clock==null)throw new ArgumentNullException(nameof(clock));
            this.Evaluate(clock.Seconds);
        }
    }
}
