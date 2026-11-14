using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using Omni.Sequencer.Path;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 自動再生の Timeline のアセット(クリップの並びの正本)を読んで使う、CosmicScale・CosmicEvents・CosmicHierarchy の監督クラスに共通の手順。
    /// </summary>
    public static class CosmicTimelineAsset{
        /// <summary>読んだクリップの並びを台本に使わせる(<c>CosmicScaleTimeline.TryUse</c> など)。</summary>
        public delegate bool LayoutUser(IReadOnlyList<LogicalTimelineClipSpec> clips,out string error);

        /// <summary>
        /// アセットのクリップの並びを読んで <paramref name="layout"/> に使わせ、監督クラスと同じ GameObject の PlayableDirector で使う。
        /// アセットが無い・並びが不正なら null を返し、理由を 1 回だけエラーで出す(Fail Closed: コードの並びへ戻らず、自動再生は進まない)。
        /// <paramref name="reported"/> は出した理由(同じ理由を毎フレーム出さない)。
        /// </summary>
        public static LogicalTimelineDriver Use(MonoBehaviour owner,TimelineAsset asset,LayoutUser layout,string tag,ref string reported){
            string error;
            if(asset==null){error="The autoplay timeline asset is not set.";}
            else if(LogicalTimelineDriver.TryReadClips(asset,out var clips,out error)){layout(clips,out error);}
            if(error!=null){
                if(reported!=error){reported=error;Debug.LogError("["+tag+"] The autoplay timeline cannot be used, so the autoplay does not advance: "+error,asset!=null?(Object)asset:owner);}
                return null;
            }
            reported=null;
            // Scene に保存した PlayableDirector を使う。無ければ(古い Scene)実行時だけ足す。
            if(!owner.TryGetComponent(out PlayableDirector director)){director=owner.gameObject.AddComponent<PlayableDirector>();director.hideFlags=HideFlags.DontSave;}
            return LogicalTimelineDriver.Use(director,asset,owner);
        }

        /// <summary>Logical Transform の列を、スクラブで書き換える値として登録する(null は飛ばす)。</summary>
        public static void AddAll(IPropertyCollector driver,L.Transform[] transforms){
            if(transforms==null){return;}
            foreach(var transform in transforms){LogicalTimelinePreview.AddLogicalTransform(driver,transform);}
        }
    }
}
