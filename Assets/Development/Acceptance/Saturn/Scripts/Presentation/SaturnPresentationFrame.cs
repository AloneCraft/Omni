using System;
using Omni.Units;

namespace Omni.Saturn{
    /// <summary>
    /// 指定SequenceTimeにおける通信UIの不変な表示状態です。
    /// <para>
    /// この値はUnity Objectや前フレーム状態を変更せず、seek・逆再生・captureでも同じ
    /// 入力から同じ字幕・立ち絵状態を返します。
    /// </para>
    /// </summary>
    public readonly struct SaturnPresentationFrame{
        /// <summary>評価したSequenceTimeです。</summary>
        public Duration SequenceTimeValue{get;}

        /// <summary>互換・表示境界用のSequenceTime秒値です。</summary>
        public double SequenceTime{
            get{
                return this.SequenceTimeValue.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>現在表示中の通信台本キュー索引です。表示中でなければ-1です。</summary>
        public int ActiveVoiceCueIndex{get;}

        /// <summary>字幕の話者名です。</summary>
        public string SpeakerName{get;}

        /// <summary>表示する字幕本文です。</summary>
        public string Subtitle{get;}

        /// <summary>字幕のフェード係数(0〜1)です。</summary>
        public float SubtitleAlpha{get;}

        /// <summary>立ち絵を表示するならtrueです。</summary>
        public bool ShowPortrait{get;}

        /// <summary>通信UIが表示中ならtrueです。</summary>
        public bool HasActiveVoiceCue{
            get{
                return this.ActiveVoiceCueIndex>=0;
            }
        }

        /// <summary>時刻評価済みの通信UIフレームを作ります。</summary>
        /// <param name="sequenceTime">評価したSequenceTime。</param>
        /// <param name="activeVoiceCueIndex">表示中の通信台本キュー索引。</param>
        /// <param name="speakerName">字幕の話者名。</param>
        /// <param name="subtitle">字幕本文。</param>
        /// <param name="subtitleAlpha">字幕のフェード係数。</param>
        /// <param name="showPortrait">立ち絵を表示するか。</param>
        public SaturnPresentationFrame(Duration sequenceTime,int activeVoiceCueIndex,string speakerName,string subtitle,float subtitleAlpha,bool showPortrait){
            this.SequenceTimeValue=sequenceTime;
            this.ActiveVoiceCueIndex=activeVoiceCueIndex;
            this.SpeakerName=speakerName;
            this.Subtitle=subtitle;
            this.SubtitleAlpha=subtitleAlpha;
            this.ShowPortrait=showPortrait;
        }

        /// <summary>互換境界用のdouble秒コンストラクターです。</summary>
        public SaturnPresentationFrame(double sequenceTime,int activeVoiceCueIndex,string speakerName,string subtitle,float subtitleAlpha,bool showPortrait)
            :this(
                Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)?fixedTime:Duration.Zero,
                activeVoiceCueIndex,
                speakerName,
                subtitle,
                subtitleAlpha,
                showPortrait){
        }
    }

    /// <summary>
    /// Presentation DefinitionとSequenceTimeから字幕・立ち絵状態を純粋に評価します。
    /// </summary>
    public static class SaturnPresentationEvaluator{
        /// <summary>指定時刻の通信UI状態を評価します。</summary>
        /// <param name="definition">通信台本とプロフィールを含む演出定義。</param>
        /// <param name="sequenceTime">評価するSequenceTime。</param>
        /// <returns>Unity Objectを書き換えない表示状態です。</returns>
        public static SaturnPresentationFrame Evaluate(SaturnPresentationDefinition definition,double sequenceTime){
            return Duration.TryFromSeconds(sequenceTime,out Duration fixedTime)
                ?Evaluate(definition,fixedTime)
                :new SaturnPresentationFrame(Duration.Zero,-1,"","",0.0f,false);
        }

        /// <summary>固定精度SequenceTimeから通信UI状態を評価します。</summary>
        public static SaturnPresentationFrame Evaluate(SaturnPresentationDefinition definition,Duration sequenceTime){
            if(definition==null){
                return new SaturnPresentationFrame(sequenceTime,-1,"","",0.0f,false);
            }

            int activeIndex=-1;
            SaturnVoiceCue activeCue=default;
            for(int i=0;i<definition.VoiceCueCount;i++){
                if(!definition.TryGetVoiceCue(i,out SaturnVoiceCue cue)||!cue.IsActiveAt(sequenceTime)){
                    continue;
                }

                // 重複キューがある場合でも、後に開始するキューを一意に選びます。
                // 正常な台本は時系列順に並ぶため、同じ時刻では後方のキューが優先されます。
                activeIndex=i;
                activeCue=cue;
            }

            if(activeIndex<0){
                return new SaturnPresentationFrame(sequenceTime,-1,"","",0.0f,false);
            }

            string speakerName=definition.VoiceProfile==null?"":definition.VoiceProfile.DisplayName;
            VoicePresentationLineResolver.Resolve(definition.VoiceProfile,in activeCue,out _,out string subtitle,out _,out bool showPortrait);
            return new SaturnPresentationFrame(sequenceTime,activeIndex,speakerName,subtitle,activeCue.EvaluateSubtitleAlpha(sequenceTime),showPortrait);
        }
    }
}
