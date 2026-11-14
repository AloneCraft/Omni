using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Sequencer.Path{
    /// <summary>キー 1 つ。時刻はクリップの中の秒(標準の Animation クリップのキーと同じ)。値はチャンネルごとの double。</summary>
    [Serializable]
    public struct LogicalKeyframe{
        [Tooltip("クリップの中の秒。")]
        public double time;
        [Tooltip("キーの名前(区間の名前など)。")]
        public string label;
        [Tooltip("チャンネルごとの値。数はクリップのチャンネルの数と同じ。")]
        public double[] values;

        public LogicalKeyframe(double time,string label,params double[] values){this.time=time;this.label=label??"";this.values=values;}
    }

    /// <summary>
    /// double のキーを持つクリップ。標準の Animation クリップの、float のカーブの代わり(大きな座標や細かい値を float に丸めない)。
    /// <para>
    /// 時刻と値の両方がアセットにある(正本)。クリップを動かす・<c>Clip In</c>・速さを変えると、標準のクリップと同じく再生が変わる。
    /// 補間はしない。値の意味と補間の式は、受け手(<see cref="ILogicalKeyframeSink"/>)が決める(リグの部品の値をキーにするのと同じ)。
    /// 読み出しは <see cref="LogicalKeyframeSequence.TryRead"/>。
    /// </para>
    /// </summary>
    [Serializable]
    public class LogicalKeyframeClip:PlayableAsset,ITimelineClipAsset{
        [SerializeField]private string[] m_Channels=Array.Empty<string>();
        [SerializeField]private List<LogicalKeyframe> m_Keys=new List<LogicalKeyframe>();

        /// <summary>チャンネルの名前(各キーの値の並び)。</summary>
        public IReadOnlyList<string> Channels=>this.m_Channels;
        /// <summary>キー(クリップの中の秒の順)。</summary>
        public IReadOnlyList<LogicalKeyframe> Keys=>this.m_Keys;

        /// <summary>チャンネルとキーを置き換える(アセットを作るとき)。</summary>
        public void SetKeys(IReadOnlyList<string> channels,IEnumerable<LogicalKeyframe> keys){
            if(channels==null)throw new ArgumentNullException(nameof(channels));
            if(keys==null)throw new ArgumentNullException(nameof(keys));
            this.m_Channels=new string[channels.Count];
            for(int i=0;i<channels.Count;i++){this.m_Channels[i]=channels[i];}
            this.m_Keys=new List<LogicalKeyframe>(keys);
        }

        /// <summary>クリップの既定の長さ = 最後のキーの時刻(標準の Animation クリップの長さと同じ)。</summary>
        public override double duration{
            get{
                double last=0;
                foreach(var key in this.m_Keys){if(double.IsFinite(key.time)&&key.time>last){last=key.time;}}
                return last>0?last:base.duration;
            }
        }

        /// <summary>Clip In と速さの変更を受け付ける。ブレンドはしない(2 つの経路の中間に意味が無い)。</summary>
        public ClipCaps clipCaps=>ClipCaps.ClipIn|ClipCaps.SpeedMultiplier;

        public override Playable CreatePlayable(PlayableGraph graph,GameObject owner){
            return ScriptPlayable<LogicalKeyframeClipBehaviour>.Create(graph);
        }
    }

    /// <summary>クリップ 1 本ぶん(値はアセットから読むので持たない)。</summary>
    public class LogicalKeyframeClipBehaviour:PlayableBehaviour{}

    /// <summary>キーフレームのトラックの評価の受け手。書くのは受け手。</summary>
    public interface ILogicalKeyframeSink{
        /// <summary>有効なクリップがある時刻(Timeline の先頭からの秒)。</summary>
        void PresentKeyframes(double sequenceSeconds);
        /// <summary>有効なクリップが無い時刻。</summary>
        void PresentNoKeyframes(double sequenceSeconds);
    }

    /// <summary>
    /// <see cref="LogicalKeyframeClip"/> を並べるトラック。結び先(<see cref="ILogicalKeyframeSink"/> の MonoBehaviour)へシーケンスの時刻を渡す。
    /// 結び先が <see cref="ILogicalTimelinePreview"/> なら、プレビューで書き換える値を登録してもらう(スクラブの後に元へ戻る)。
    /// </summary>
    [TrackClipType(typeof(LogicalKeyframeClip))]
    [TrackBindingType(typeof(MonoBehaviour))]
    [TrackColor(0.86f,0.62f,0.32f)]
    public class LogicalKeyframeTrack:TrackAsset{
        public override Playable CreateTrackMixer(PlayableGraph graph,GameObject go,int inputCount){
            return ScriptPlayable<LogicalKeyframeMixerBehaviour>.Create(graph,inputCount);
        }

        public override void GatherProperties(PlayableDirector director,IPropertyCollector driver){
            LogicalTimelinePreview.Gather(this,director,driver);
            base.GatherProperties(director,driver);
        }
    }

    /// <summary>有効なクリップがあれば、シーケンスの時刻を受け手へ渡す。</summary>
    public class LogicalKeyframeMixerBehaviour:PlayableBehaviour{
        public override void ProcessFrame(Playable playable,FrameData info,object playerData){
            if(!(playerData is ILogicalKeyframeSink sink)){return;}
            double sequence=playable.GetGraph().GetRootPlayable(0).GetTime();
            bool active=false;
            for(int i=0;i<playable.GetInputCount();i++){if(playable.GetInputWeight(i)>0){active=true;break;}}
            if(active){sink.PresentKeyframes(sequence);}else{sink.PresentNoKeyframes(sequence);}
        }
    }

    /// <summary>
    /// Timeline のアセットから読んだキーの並び(時刻は Timeline の先頭からの秒)。アセットが正本で、これはその読み出し。
    /// </summary>
    public sealed class LogicalKeyframeSequence{
        private LogicalKeyframeSequence(string[] channels,double[] times,string[] labels,double[][] values,LogicalKeyframeClip clip){
            this.Channels=channels;this.Times=times;this.Labels=labels;this.Values=values;this.Clip=clip;
        }

        public IReadOnlyList<string> Channels{get;}
        /// <summary>キーの時刻(Timeline の先頭からの秒)。増える順。</summary>
        public IReadOnlyList<double> Times{get;}
        public IReadOnlyList<string> Labels{get;}
        /// <summary>キーごとの値(チャンネルの順)。</summary>
        public IReadOnlyList<double[]> Values{get;}
        /// <summary>読んだクリップ(変更の検出用)。</summary>
        public LogicalKeyframeClip Clip{get;}
        public int Count=>this.Times.Count;

        /// <summary>チャンネルの番号。無ければ -1。</summary>
        public int ChannelIndex(string name){
            for(int i=0;i<this.Channels.Count;i++){if(string.Equals(this.Channels[i],name,StringComparison.Ordinal)){return i;}}
            return -1;
        }

        /// <summary>
        /// <paramref name="asset"/> の <see cref="LogicalKeyframeTrack"/>(ちょうど 1 本)の、ちょうど 1 本のクリップのキーを読む。
        /// 時刻は標準のクリップと同じく <c>start + (key.time − clipIn) ÷ timeScale</c>。
        /// 外れたら(トラック・クリップの数、キーが 2 個未満、時刻が増えない・有限でない、値の数がチャンネルの数と違う、キーがクリップの範囲の外)
        /// false と理由を返す(Fail Closed。呼ぶ側はコードの値へ戻らない)。
        /// </summary>
        public static bool TryRead(TimelineAsset asset,out LogicalKeyframeSequence sequence,out string error){
            sequence=null;
            if(asset==null){error="The timeline asset is missing.";return false;}
            LogicalKeyframeTrack track=null;
            foreach(var output in asset.GetOutputTracks()){
                if(output is LogicalKeyframeTrack keyframes){
                    if(track!=null){error="The timeline has more than one Logical keyframe track.";return false;}
                    track=keyframes;
                }
            }
            if(track==null){error="The timeline has no Logical keyframe track.";return false;}
            TimelineClip clip=null;
            foreach(var c in track.GetClips()){
                if(clip!=null){error="The Logical keyframe track has more than one clip.";return false;}
                clip=c;
            }
            if(clip==null||!(clip.asset is LogicalKeyframeClip keyClip)){error="The Logical keyframe track has no keyframe clip.";return false;}
            return TryRead(keyClip,clip.start,clip.clipIn,clip.timeScale,clip.duration,out sequence,out error);
        }

        /// <summary>クリップの配置(開始・Clip In・速さ・長さ)を明示して読む(テストと、アセット以外から組む場合)。</summary>
        public static bool TryRead(LogicalKeyframeClip clip,double start,double clipIn,double timeScale,double clipDuration,out LogicalKeyframeSequence sequence,out string error){
            sequence=null;
            if(clip==null){error="The keyframe clip is missing.";return false;}
            if(!double.IsFinite(start)||!double.IsFinite(clipIn)||!(timeScale>0)||!double.IsFinite(timeScale)||!(clipDuration>0)){error="The clip placement is invalid.";return false;}
            int channels=clip.Channels.Count;
            if(channels==0){error="The keyframe clip has no channels.";return false;}
            var keys=clip.Keys;
            if(keys.Count<2){error="The keyframe clip needs at least two keys.";return false;}
            const double tolerance=1e-9;
            double localEnd=clipIn+clipDuration*timeScale;
            var times=new double[keys.Count];var labels=new string[keys.Count];var values=new double[keys.Count][];
            for(int i=0;i<keys.Count;i++){
                var key=keys[i];
                if(!double.IsFinite(key.time)){error="Key "+i+" has an invalid time.";return false;}
                if(i>0&&!(key.time>keys[i-1].time)){error="Key "+i+" ("+key.label+") is not later than the previous key.";return false;}
                if(key.time<clipIn-tolerance||key.time>localEnd+tolerance){error="Key "+i+" ("+key.label+") is outside the clip (trim or extend the clip to include every key).";return false;}
                if(key.values==null||key.values.Length!=channels){error="Key "+i+" ("+key.label+") has "+(key.values==null?0:key.values.Length)+" values for "+channels+" channels.";return false;}
                var copy=new double[channels];
                for(int c=0;c<channels;c++){
                    if(!double.IsFinite(key.values[c])){error="Key "+i+" ("+key.label+") has an invalid value for "+clip.Channels[c]+".";return false;}
                    copy[c]=key.values[c];
                }
                times[i]=start+(key.time-clipIn)/timeScale;labels[i]=key.label??"";values[i]=copy;
            }
            var names=new string[channels];
            for(int c=0;c<channels;c++){names[c]=clip.Channels[c];}
            sequence=new LogicalKeyframeSequence(names,times,labels,values,clip);
            error=null;return true;
        }
    }
}
