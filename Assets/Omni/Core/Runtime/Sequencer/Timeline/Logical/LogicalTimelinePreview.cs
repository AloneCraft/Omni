using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Omni.Sequencer.Path{
    /// <summary>
    /// Timeline ウィンドウのプレビュー(スクラブ)で受け手が書き換える値を、Timeline へ知らせる受け手。
    /// <para>
    /// 標準の Animation トラックと同じく、ここで登録した値は、プレビューの間だけ変わり、プレビューを終えると元の値へ戻る。
    /// Scene も「変更あり」にならない。登録しないと、スクラブで動いた値がそのまま残り、Scene を保存すると保存される。
    /// </para>
    /// </summary>
    public interface ILogicalTimelinePreview{
        /// <summary>プレビューで書き換える部品を <paramref name="driver"/> へ登録する(例: <c>driver.AddFromComponent(gameObject, component)</c>)。</summary>
        void GatherPreviewProperties(PlayableDirector director,IPropertyCollector driver);
        /// <summary>
        /// Edit Mode で Timeline のグラフが壊されたとき(プレビューを終えた・グラフを作り直した)に呼ぶ。登録した値は Timeline が戻すので、
        /// 受け手は自分の中の状態(再生位置など、Scene に無い値)を、プレビューの前へ戻す。Play 中は呼ばない。
        /// </summary>
        void EndPreview();
    }

    /// <summary>トラックの <c>GatherProperties</c> から、結び先の受け手へ登録を頼む。</summary>
    public static class LogicalTimelinePreview{
        /// <summary>
        /// <paramref name="track"/> の結び先が <see cref="ILogicalTimelinePreview"/> を実装していれば、登録を頼む。
        /// 中継(<see cref="LogicalTimelineSinkRelay"/>)は実行時だけの物なので登録しない。
        /// </summary>
        public static void Gather(TrackAsset track,PlayableDirector director,IPropertyCollector driver){
            if(track==null||director==null||driver==null){return;}
            if(director.GetGenericBinding(track) is ILogicalTimelinePreview preview){preview.GatherPreviewProperties(director,driver);}
        }

        /// <summary>トラックのミキサーが壊されたとき(Edit Mode だけ)、結び先へプレビューの終わりを知らせる。</summary>
        public static void End(object bound){
            if(Application.isPlaying){return;}
            if(bound is ILogicalTimelinePreview preview&&(!(bound is Object unityObject)||unityObject!=null)){preview.EndPreview();}
        }

        /// <summary>
        /// Logical の Transform と、それが書く Unity の Transform を登録する(Logical の位置・回転・縮尺の raw と、表示の Transform)。
        /// </summary>
        public static void AddLogicalTransform(IPropertyCollector driver,Omni.Logical.Transform logical){
            if(driver==null||logical==null){return;}
            driver.AddFromComponent(logical.gameObject,logical);
            driver.AddFromComponent(logical.gameObject,logical.transform);
        }
    }
}
